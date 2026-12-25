using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ExcelDataReader;
using Odd.Core;
using Tomlyn;
using Tomlyn.Model;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;
using Core = Odd.Core.Engine;

namespace OddConverter.Engine;

/// <summary>
/// Converts Excel, CSV and TSV tables, and JSON, YAML and TOML data. Values stay what they are: 007 does not become 7.
/// Reading CSV and writing every table is the work of the Rust engine, in core/engine.
/// </summary>
internal static partial class Tables
{
    /// <param name="Rows">Text, a number, true or false, a date, or nothing.</param>
    internal sealed record Sheet(string Name, List<object?[]> Rows);

    private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonDocumentOptions Forgiving = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 256 };

    private static readonly Message OnlyValues = new("Only the values are in the new file, not the formulas and the formatting.") { IsLoss = true };

    public static (string[] Files, Message? Note) Convert(Source source, Format target, Options options, CancellationToken stop)
    {
        string name = options.NameFor(source);
        Message? note = null;
        if (source.Format.Kind == Kind.Data && target.Kind == Kind.Data)
            return ([Images.Save(ToText(ReadData(source, out note), target, ref note), source, target, options, stop)], note);

        if (source.Format == Formats.Csv || source.Format == Formats.Tsv)
        {
            var text = Texts.ReadUtf8(source.Path, out note);
            var ask = Question(target).Yes(true).Text(name).Text(source.Format == Formats.Tsv ? "\t" : "").Bytes(text.Span);
            return ([Images.Save(Make(ask, ref note, stop), source, target, options, stop)], note);
        }

        List<Sheet> sheets = source.Format.Kind == Kind.Data ? [FromJson(ReadData(source, out note), name)] : ReadExcel(source, stop);
        sheets = [.. sheets.Where(sheet => sheet.Rows.Exists(row => row.Length > 0))];
        if (source.Format.Kind == Kind.Table && target == Formats.Xlsx)
            note = OnlyValues;
        if (target == Formats.Xlsx || sheets.Count < 2)
            return ([Images.Save(Make(Question(target).Yes(false).List(sheets, Write), ref note, stop), source, target, options, stop)], note);

        using var all = new SafeFile(Conversion.FolderOf(source, options), "");
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in sheets)
        {
            string clean = string.Concat(sheet.Name.Select(letter => Path.GetInvalidFileNameChars().Contains(letter) || letter is ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '_' : letter)).Trim(' ', '.');
            string unique = clean.Length == 0 ? "Sheet" : clean;
            for (int i = 2; !used.Add(unique); i++)
                unique = $"{clean} ({i})";
            var bytes = Make(Question(target).Yes(false).List([sheet], Write), ref note, stop);
            Images.CheckSize(bytes.Length, options);
            File.WriteAllBytes(Path.Combine(all.Path, unique + target.Extension), bytes);
        }

        string kept = all.Keep(source, options, "", stop);
        return ([.. Directory.GetFiles(kept).Order(StringComparer.Ordinal)], new("{0} sheets, in a folder.", sheets.Count));
    }

    private static Ask Question(Format target) => new Ask().Number(target == Formats.Xlsx ? 0 : target == Formats.Json ? 1 : target == Formats.Csv ? 2 : 3);

    /// <summary>Has the engine write the file. The function is <c>table</c> in core/engine/src/lib.rs.</summary>
    private static byte[] Make(Ask ask, ref Message? note, CancellationToken stop)
    {
        var (rows, isOpen, isCut, isTooLarge, file) = Core.RunAsync("table", ask, (ref Answer answer) => (answer.Number(), answer.Yes(), answer.Yes(), answer.Yes(), answer.Bytes().ToArray()), cancel: stop).GetAwaiter().GetResult();
        if (rows == 0)
            throw new ConversionException("The table is empty.");
        if (isTooLarge)
            throw new ConversionException("The table is too large for Excel.");
        if (rows == 1 && file.AsSpan().SequenceEqual("[]\n"u8))
            note = new("The table has only one row. Its values became the names, so the list is empty.") { IsLoss = true };
        if (isOpen)
            note = new("A quotation mark is never closed, so the rest of the table became one cell.") { IsLoss = true };
        else if (isCut)
            note ??= new("Excel can't hold very long text in one cell, so some of it was cut.") { IsLoss = true };
        return file;
    }

    private static void Write(Ask ask, Sheet sheet) => ask.Text(sheet.Name).List(sheet.Rows, (_, row) => ask.List(row, Write));

    /// <summary>The number before each value says what it is: text stays text, even when it looks like a number. See <c>Sheet::ask</c> in core/engine/src/sheet.rs.</summary>
    private static void Write(Ask ask, object? value)
    {
        string written = Written(value);
        _ = value switch
        {
            null => ask.Count(0),
            bool yes => ask.Count(3).Yes(yes),
            double or decimal or int => ask.Count(4).Text(written).Text(((IFormattable)value).ToString(null, CultureInfo.InvariantCulture)),
            DateTime { Year: >= 1901 } date => ask.Count(5).Text(written).Text(date.ToOADate().ToString(CultureInfo.InvariantCulture)).Yes(date.TimeOfDay != TimeSpan.Zero),
            _ => ask.Count(2).Text(written),
        };
    }

    internal static string Written(object? value) => value switch
    {
        null => "",
        bool yes => yes ? "true" : "false",
        DateTime { TimeOfDay.Ticks: 0 } day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime time => time.ToString(time.Millisecond == 0 ? "yyyy-MM-dd HH:mm:ss" : "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
        TimeSpan span => span.ToString("c", CultureInfo.InvariantCulture),
        double number => Rounded(number),
        IFormattable other => other.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    /// <summary>Excel keeps 15 digits, and 0.1 + 0.2 should not come out as 0.30000000000000004.</summary>
    private static string Rounded(double number)
    {
        string text = number.ToString("G15", CultureInfo.InvariantCulture);
        return text.Contains('E', StringComparison.Ordinal) && Exact(text) is { } plain ? plain.ToString(CultureInfo.InvariantCulture) : text;
    }

    /// <summary>A number of up to 15 digits without an exponent, or null when it is too small or too large for that.</summary>
    private static decimal? Exact(string number)
    {
        static string Digits(IFormattable value) => value.ToString("E14", CultureInfo.InvariantCulture);
        return decimal.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal exact) && Digits(exact) == Digits(double.Parse(number, CultureInfo.InvariantCulture)) ? exact : null;
    }

    // Excel

    private static List<Sheet> ReadExcel(Source source, CancellationToken stop)
    {
        _ = Texts.Decode([], out _); // the letters of old files
        try
        {
            using var file = new FileStream(source.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = ExcelReaderFactory.CreateReader(file);
            var sheets = new List<Sheet>();
            do
            {
                var rows = new List<object?[]>();
                while (reader.Read())
                {
                    stop.ThrowIfCancellationRequested();
                    var row = new object?[reader.FieldCount];
                    for (int i = 0; i < row.Length; i++)
                        row[i] = reader.GetCellError(i) is { } error ? Shown(error) : reader.GetValue(i) is DateTime { Year: 1899 } hour ? hour.TimeOfDay : reader.GetValue(i);
                    rows.Add(row);
                }

                Trim(rows);
                sheets.Add(new Sheet(reader.Name, rows));
            }
            while (reader.NextResult());
            return sheets;
        }
        catch (ExcelDataReader.Exceptions.InvalidPasswordException ex)
        {
            throw new ConversionException("This file has a password.", ex);
        }
        catch (Exception ex) when (ex is ExcelDataReader.Exceptions.ExcelReaderException or InvalidDataException or System.Xml.XmlException)
        {
            throw new ConversionException(Problems.Damaged, ex);
        }
    }

    private static string Shown(CellError error) => error switch
    {
        CellError.DIV0 => "#DIV/0!",
        CellError.NA => "#N/A",
        CellError.NAME => "#NAME?",
        CellError.NULL => "#NULL!",
        CellError.NUM => "#NUM!",
        CellError.REF => "#REF!",
        CellError.VALUE => "#VALUE!",
        _ => "#" + error,
    };

    /// <summary>Leaves out the empty rows and columns at the end, of which Excel files often have thousands.</summary>
    private static void Trim(List<object?[]> rows)
    {
        static bool IsEmpty(object? value) => value is null or "";
        int last = rows.FindLastIndex(row => !Array.TrueForAll(row, IsEmpty));
        rows.RemoveRange(last + 1, rows.Count - last - 1);
        int columns = rows.Count == 0 ? 0 : rows.Max(row => Array.FindLastIndex(row, value => !IsEmpty(value)) + 1);
        for (int i = 0; i < rows.Count; i++)
            if (rows[i].Length != columns)
                rows[i] = [.. rows[i].Take(columns), .. Enumerable.Repeat<object?>(null, Math.Max(0, columns - rows[i].Length))];
    }

    // JSON

    private static Sheet FromJson(JsonNode? data, string name)
    {
        if (data is not JsonArray list)
            throw new ConversionException("Only a list can become a table.");
        if (list.All(item => item is JsonArray))
            return new Sheet(name, [.. list.Select(item => item!.AsArray().Select(Cell).ToArray())]);

        var columns = new List<string>();
        var titles = new HashSet<string>();
        var known = new Dictionary<string, int>();
        var rows = new List<Dictionary<int, object?>>();
        foreach (var item in list)
        {
            var row = new Dictionary<int, object?>();
            if (item is JsonObject fields)
                Flatten(fields, "", row);
            else
                row[Column("value", "value")] = Cell(item);
            rows.Add(row);
        }

        if (columns.Count > 16_384)
            throw new ConversionException("This would become a table with too many columns.");
        return new Sheet(name, [[.. columns], .. rows.Select(row => Enumerable.Range(0, columns.Count).Select(i => row.GetValueOrDefault(i)).ToArray())]);

        // "a.b" can be a name, and also a name in a name. Those are two columns.
        int Column(string place, string title)
        {
            if (!known.TryGetValue(place, out int index))
            {
                known[place] = index = columns.Count;
                string unique = title;
                for (int i = 2; !titles.Add(unique); i++)
                    unique = $"{title} ({i})";
                columns.Add(unique);
            }

            return index;
        }

        void Flatten(JsonObject fields, string prefix, Dictionary<int, object?> row)
        {
            foreach (var (key, value) in fields)
            {
                if (value is JsonObject { Count: > 0 } inner)
                    Flatten(inner, prefix + key + "\0", row);
                else
                    row[Column(prefix + key, (prefix + key).Replace('\0', '.'))] = Cell(value);
            }
        }
    }

    private static object? Cell(JsonNode? value) => value switch
    {
        null => null,
        JsonValue single when single.GetValueKind() == JsonValueKind.String => single.GetValue<string>(),
        JsonValue single when single.GetValueKind() is JsonValueKind.True or JsonValueKind.False => single.GetValueKind() == JsonValueKind.True,
        JsonValue single => Number(single.ToJsonString()),
        _ => value.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }),
    };

    /// <summary>Tables hold 15 digits. What has more stays as it was written, as text.</summary>
    private static object Number(string text)
    {
        if (text.Split('e', 'E')[0].Count(char.IsAsciiDigit) > 15)
            return text;
        return Exact(text) is { } exact ? exact : double.Parse(text, CultureInfo.InvariantCulture) is var number && double.IsFinite(number) ? number : text;
    }

    // JSON, YAML and TOML

    private static JsonNode? ReadData(Source source, out Message? note)
    {
        string text = Texts.Read(source.Path, out note);
        try
        {
            if (source.Format == Formats.Json)
            {
                using var document = JsonDocument.Parse(text, Forgiving);
                return FromJson(document.RootElement, ref note);
            }

            if (source.Format == Formats.Toml)
                return FromToml(TomlSerializer.Deserialize<TomlTable>(text) ?? []);
            var yaml = new YamlStream();
            yaml.Load(new StringReader(text));
            int budget = 5_000_000; // a small file can refer to itself until it fills the memory
            var documents = yaml.Documents.Select(document => FromYaml(document.RootNode, ref budget, 0)).ToList();
            return documents.Count switch { 0 => null, 1 => documents[0], _ => new JsonArray([.. documents]) };
        }
        catch (JsonException ex)
        {
            throw new ConversionException(new("There is a mistake in line {0}.", (ex.LineNumber ?? 0) + 1), ex);
        }
        catch (InvalidOperationException ex)
        {
            throw new ConversionException(Problems.Damaged, ex); // half of an emoji
        }
        catch (YamlException ex)
        {
            throw new ConversionException(new("There is a mistake in line {0}.", ex.Start.Line), ex);
        }
        catch (TomlException ex)
        {
            throw new ConversionException(ex.Line is { } line ? new("There is a mistake in line {0}.", line) : Problems.Damaged, ex);
        }
    }

    private static JsonNode? FromJson(JsonElement value, ref Message? note)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Null:
                return null;
            case JsonValueKind.Array:
                var list = new JsonArray();
                foreach (var item in value.EnumerateArray())
                    list.Add(FromJson(item, ref note));
                return list;
            case JsonValueKind.Object:
                var fields = new JsonObject();
                foreach (var field in value.EnumerateObject())
                {
                    if (fields.ContainsKey(field.Name))
                        note ??= new("A name is there twice, so only its last value is in the result.") { IsLoss = true };
                    fields[field.Name] = FromJson(field.Value, ref note);
                }

                return fields;
            case JsonValueKind.String:
                return JsonValue.Create(value.GetString());
            default:
                return JsonValue.Create(value.Clone());
        }
    }

    private static byte[] ToText(JsonNode? data, Format target, ref Message? note)
    {
        string text;
        if (target == Formats.Json)
        {
            text = data?.ToJsonString(Readable) ?? "null";
        }
        else if (target == Formats.Yaml)
        {
            var writer = new StringWriter { NewLine = "\n" };
            new YamlStream(new YamlDocument(ToYaml(data))).Save(writer, assignAnchors: false);
            text = writer.ToString().Replace("\r\n", "\n", StringComparison.Ordinal); // it has its own idea of how a line ends
            text = text.EndsWith("...\n", StringComparison.Ordinal) ? text[..^4] : text;
        }
        else
        {
            if (data is not JsonObject table)
                throw new ConversionException("TOML can only hold names with values, and this is a list.");
            text = TomlSerializer.Serialize(ToToml(table, ref note));
        }

        return new UTF8Encoding(false).GetBytes(text.TrimEnd('\n') + "\n");
    }

    private static JsonNode? FromYaml(YamlNode node, ref int budget, int depth)
    {
        if (--budget < 0 || depth > 200)
            throw new ConversionException(Problems.Damaged);
        switch (node)
        {
            case YamlSequenceNode list:
                var items = new JsonArray();
                foreach (var item in list)
                    items.Add(FromYaml(item, ref budget, depth + 1));
                return items;
            case YamlMappingNode map:
                var fields = new JsonObject();
                foreach (var (key, value) in map.OrderBy(pair => pair.Key is YamlScalarNode { Value: "<<" } ? 0 : 1))
                {
                    if (key is YamlScalarNode { Value: "<<", Style: ScalarStyle.Plain })
                    {
                        foreach (var merged in value is YamlSequenceNode several ? several.Reverse() : [value])
                            if (FromYaml(merged, ref budget, depth + 1) is JsonObject more)
                                foreach (var (name, one) in more.ToList())
                                    fields[name] = one?.DeepClone();
                        continue;
                    }

                    fields[key is YamlScalarNode simple ? simple.Value ?? "" : key.ToString()] = FromYaml(value, ref budget, depth + 1);
                }

                return fields;
            case YamlScalarNode scalar:
                string text = scalar.Value ?? "";
                if (scalar.Style is not (ScalarStyle.Plain or ScalarStyle.Any) || !scalar.Tag.IsEmpty && scalar.Tag.Value.EndsWith(":str", StringComparison.Ordinal))
                    return JsonValue.Create(text);
                return FromPlain(text);
            default:
                throw new ConversionException(Problems.Damaged);
        }
    }

    /// <summary>What an unquoted word means in YAML 1.2. "no" is a word there, and also a country.</summary>
    private static JsonNode? FromPlain(string text)
    {
        if (text is "" or "~" or "null" or "Null" or "NULL")
            return null;
        if (text is "true" or "True" or "TRUE")
            return JsonValue.Create(true);
        if (text is "false" or "False" or "FALSE")
            return JsonValue.Create(false);
        if (JsonNumber().IsMatch(text))
            return JsonNode.Parse(text);
        if (YamlNumber().IsMatch(text) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
            return JsonValue.Create(number);
        if (text.StartsWith("0x", StringComparison.Ordinal) && long.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long hex))
            return JsonValue.Create(hex);
        return JsonValue.Create(text);
    }

    [GeneratedRegex(@"^-?(0|[1-9]\d*)(\.\d+)?([eE][-+]?\d+)?$")] private static partial Regex JsonNumber();
    // 01234 would be a number too, but whoever writes it so means a zip code.
    [GeneratedRegex(@"^[-+]?(\.\d+|(0|[1-9]\d*)(\.\d*)?)([eE][-+]?\d+)?$")] private static partial Regex YamlNumber();
    [GeneratedRegex(@"^([-+]?[.\d]|0x|0o|~|\d{4}-)|^(null|true|false|yes|no|on|off|y|n|\.nan|\.inf)$", RegexOptions.IgnoreCase)] private static partial Regex LooksLikeMore();

    private static YamlNode ToYaml(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return new YamlScalarNode("null") { Style = ScalarStyle.Plain };
            case JsonArray list:
                return new YamlSequenceNode(list.Select(ToYaml)) { Style = list.Count == 0 ? SequenceStyle.Flow : SequenceStyle.Block };
            case JsonObject fields:
                return new YamlMappingNode(fields.Select(pair => KeyValuePair.Create((YamlNode)Word(pair.Key), ToYaml(pair.Value)))) { Style = fields.Count == 0 ? MappingStyle.Flow : MappingStyle.Block };
            default:
                return node.GetValueKind() == JsonValueKind.String ? Word(node.GetValue<string>()) : new YamlScalarNode(node.ToJsonString()) { Style = ScalarStyle.Plain };
        }

        // Only text with simple lines looks right without quotes. In quotes, every letter has a way to be written.
        static YamlScalarNode Word(string text) => new(text) { Style = text.Length == 0 || LooksLikeMore().IsMatch(text) || NeedsQuotes().IsMatch(text) ? ScalarStyle.DoubleQuoted : text.Contains('\n', StringComparison.Ordinal) ? ScalarStyle.Literal : ScalarStyle.Any };
    }

    [GeneratedRegex(@"[\p{Cc}\u2028\u2029\uFEFF-[\n]]|^\s|\n\n\z|[^\S\n](\n|\z)")] private static partial Regex NeedsQuotes();

    private static JsonNode? FromToml(object? value) => value switch
    {
        null => null,
        TomlTable table => new JsonObject(table.Select(pair => KeyValuePair.Create(pair.Key, FromToml(pair.Value)))),
        TomlTableArray tables => new JsonArray([.. tables.Select(FromToml)]),
        TomlArray list => new JsonArray([.. list.Select(FromToml)]),
        string text => JsonValue.Create(text),
        bool yes => JsonValue.Create(yes),
        long number => JsonValue.Create(number),
        double number => double.IsFinite(number) ? JsonValue.Create(number) : JsonValue.Create(number.ToString(CultureInfo.InvariantCulture)),
        _ => JsonValue.Create(value.ToString()),
    };

    private static TomlTable ToToml(JsonObject fields, ref Message? note)
    {
        var table = new TomlTable();
        // Simple values come first: after a [heading], everything belongs to that.
        foreach (var (key, value) in fields.OrderBy(pair => pair.Value is JsonObject || pair.Value is JsonArray { Count: > 0 } list && list.All(item => item is JsonObject) ? 1 : 0))
            if (value is not null)
                table[key] = ToTomlValue(value, ref note);
            else
                note ??= new("TOML can't hold empty values, so they were left out.") { IsLoss = true };
        return table;
    }

    private static object ToTomlValue(JsonNode value, ref Message? note)
    {
        switch (value)
        {
            case JsonObject inner:
                return ToToml(inner, ref note);
            case JsonArray { Count: > 0 } list when list.All(item => item is JsonObject):
                var tables = new TomlTableArray();
                foreach (var item in list)
                    tables.Add(ToToml(item!.AsObject(), ref note));
                return tables;
            case JsonArray list:
                var items = new TomlArray();
                foreach (var item in list)
                    items.Add(item is null ? throw new ConversionException("There is an empty place in a list, and TOML can't hold that.") : ToTomlValue(item, ref note));
                return items;
            default:
                if (value.GetValueKind() == JsonValueKind.String)
                    return value.GetValue<string>();
                if (value.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
                    return value.GetValueKind() == JsonValueKind.True;
                string text = value.ToJsonString();
                if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long whole))
                    return whole;
                if (text.AsSpan().IndexOfAny('.', 'e', 'E') >= 0 && double.Parse(text, CultureInfo.InvariantCulture) is var number && double.IsFinite(number))
                    return number;
                note ??= new("TOML can't hold numbers that large, so they became text.") { IsLoss = true };
                return text;
        }
    }
}
