using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ExcelDataReader;
using Tomlyn;
using Tomlyn.Model;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace OddConverter.Engine;

/// <summary>Converts Excel, CSV and TSV tables, and JSON, YAML and TOML data. Values stay what they are: 007 does not become 7.</summary>
internal static partial class Tables
{
    /// <param name="Rows">Text, a number, true or false, a date, or nothing.</param>
    internal sealed record Sheet(string Name, List<object?[]> Rows);

    private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonDocumentOptions Forgiving = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 256 };

    public static (string[] Files, Message? Note) Convert(Source source, Format target, Options options, CancellationToken stop)
    {
        string name = Path.GetFileNameWithoutExtension(source.Path);
        Message? note = null;
        if (source.Format.Kind == Kind.Data && target.Kind == Kind.Data)
            return ([Images.Save(ToText(ReadData(source, out note), target, ref note), source, target, options, stop)], note);

        List<Sheet> sheets;
        if (source.Format.Kind == Kind.Data)
        {
            sheets = [FromJson(ReadData(source, out note), name)];
        }
        else if (source.Format == Formats.Csv || source.Format == Formats.Tsv)
        {
            sheets = [new Sheet(name, ParseText(Texts.Read(source.Path, out note), source.Format == Formats.Tsv ? '\t' : null, out bool isOpen))];
            if (isOpen)
                note = new("A quotation mark is never closed, so the rest of the table became one cell.") { IsLoss = true };
        }
        else
        {
            sheets = ReadExcel(source);
        }

        sheets = [.. sheets.Where(sheet => sheet.Rows.Count > 0)];
        if (sheets.Count == 0)
            throw new ConversionException("The table is empty.");
        if (target == Formats.Xlsx)
        {
            if (sheets.Any(sheet => sheet.Rows.Any(row => row.Any(cell => cell is string text && text.Length > ExcelWriter.MostLetters))))
                note ??= new("Excel can't hold very long text in one cell, so some of it was cut.") { IsLoss = true };
            return ([Images.Save(ExcelWriter.Write(sheets), source, target, options, stop)], note);
        }

        if (sheets.Count == 1)
            return ([Images.Save(ToBytes(sheets[0], target), source, target, options, stop)], note);

        using var all = new SafeFile(Conversion.FolderOf(source, options), "");
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in sheets)
        {
            string clean = string.Concat(sheet.Name.Select(letter => Path.GetInvalidFileNameChars().Contains(letter) || letter is ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '_' : letter)).Trim(' ', '.');
            string unique = clean.Length == 0 ? "Sheet" : clean;
            for (int i = 2; !used.Add(unique); i++)
                unique = $"{clean} ({i})";
            var bytes = ToBytes(sheet, target);
            Images.CheckSize(bytes.Length, options);
            File.WriteAllBytes(Path.Combine(all.Path, unique + target.Extension), bytes);
        }

        string kept = all.Keep(name, "", options.KeepDates ? source : null, stop);
        return ([.. Directory.GetFiles(kept).Order(StringComparer.Ordinal)], new("{0} sheets, in a folder.", sheets.Count));
    }

    private static byte[] ToBytes(Sheet sheet, Format target)
    {
        if (target == Formats.Json)
            return new UTF8Encoding(false).GetBytes(ToJson(sheet).ToJsonString(Readable) + "\n");
        char between = target == Formats.Tsv ? '\t' : ',';
        var text = new StringBuilder();
        foreach (var row in sheet.Rows)
        {
            for (int i = 0; i < row.Length; i++)
            {
                if (i > 0)
                    text.Append(between);
                string value = Written(row[i]);
                bool quote = value.AsSpan().IndexOfAny([between, '"', '\n', '\r']) >= 0 || value.Length > 0 && (value[0] == ' ' || value[^1] == ' ');
                text.Append(quote ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : value);
            }

            text.Append("\r\n");
        }

        string all = text.ToString();
        // Excel takes a CSV for old Windows text unless it starts with this mark. Where it makes no difference, it is left out.
        return new UTF8Encoding(!Ascii.IsValid(all)) is var utf && utf.Preamble.Length > 0 ? [.. utf.Preamble, .. utf.GetBytes(all)] : utf.GetBytes(all);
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

    private static List<Sheet> ReadExcel(Source source)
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
                    var row = new object?[reader.FieldCount];
                    for (int i = 0; i < row.Length; i++)
                        row[i] = reader.GetCellError(i) is not null ? null : reader.GetValue(i) is DateTime { Year: 1899 } hour ? hour.TimeOfDay : reader.GetValue(i);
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

    // CSV

    /// <param name="between">Found out when it is null: many countries use a semicolon.</param>
    /// <param name="isOpen">A quotation mark was never closed.</param>
    internal static List<object?[]> ParseText(string text, char? between, out bool isOpen)
    {
        if (text.StartsWith("sep=", StringComparison.OrdinalIgnoreCase) && text.Length > 5)
        {
            between = text[4];
            text = text[(text.IndexOf('\n') + 1)..];
        }

        char separator = between ?? FindSeparator(text);
        var rows = new List<object?[]>();
        var row = new List<object?>();
        var value = new StringBuilder();
        bool quoted = false, wasQuoted = false;
        for (int i = 0; i <= text.Length; i++)
        {
            char letter = i < text.Length ? text[i] : '\n';
            if (quoted && i < text.Length)
            {
                if (letter != '"')
                    value.Append(letter);
                else if (i + 1 < text.Length && text[i + 1] == '"')
                    value.Append(text[++i]);
                else
                    quoted = false;
                continue;
            }

            if (letter == '"' && value.Length == 0 && !wasQuoted)
            {
                quoted = wasQuoted = true;
            }
            else if (letter == separator || letter is '\n' or '\r')
            {
                row.Add(value.Length == 0 && !wasQuoted ? null : value.ToString());
                value.Clear();
                wasQuoted = false;
                if (letter == separator && i < text.Length)
                    continue;
                if (letter == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    i++;
                if (row.Count > 1 || row[0] is not null)
                    rows.Add([.. row]);
                row.Clear();
            }
            else
            {
                value.Append(letter);
            }
        }

        isOpen = quoted;
        Trim(rows);
        return rows;
    }

    private static char FindSeparator(string text)
    {
        var counts = new Dictionary<char, int> { [','] = 0, [';'] = 0, ['\t'] = 0, ['|'] = 0 };
        bool quoted = false;
        foreach (char letter in text)
        {
            if (letter == '"')
                quoted = !quoted;
            else if (!quoted && letter is '\n' or '\r')
                break;
            else if (!quoted && counts.ContainsKey(letter))
                counts[letter]++;
        }

        return counts.MaxBy(pair => pair.Value).Key;
    }

    /// <summary>Only what comes out just the same again is a number. Phone numbers, zip codes and long card numbers stay text.</summary>
    internal static object? Meant(object? value)
    {
        if (value is not string text)
            return value;
        if (text is "true" or "TRUE")
            return true;
        if (text is "false" or "FALSE")
            return false;
        return PlainNumber().IsMatch(text) && text.Count(char.IsAsciiDigit) <= 15 ? decimal.Parse(text, NumberStyles.Number, CultureInfo.InvariantCulture) : text;
    }

    [GeneratedRegex(@"^-?(0|[1-9]\d*)(\.\d*[1-9])?$")] private static partial Regex PlainNumber();

    // JSON

    private static JsonArray ToJson(Sheet sheet)
    {
        var names = new List<string>();
        for (int i = 0; i < sheet.Rows[0].Length; i++)
        {
            string name = Written(sheet.Rows[0][i]), unique = name.Length == 0 ? $"column{i + 1}" : name;
            for (int number = 2; names.Contains(unique); number++)
                unique = $"{name}{number}";
            names.Add(unique);
        }

        return new JsonArray([.. sheet.Rows.Skip(1).Select(row => new JsonObject(names.Select((name, i) => KeyValuePair.Create(name, ToNode(row[i])))))]);
    }

    private static JsonNode? ToNode(object? value) => Meant(value) switch
    {
        null => null,
        bool yes => JsonValue.Create(yes),
        decimal number => JsonValue.Create(number),
        double number => JsonNode.Parse(Rounded(number) is var text && double.IsFinite(number) ? text : "null"),
        int number => JsonValue.Create(number),
        var other => JsonValue.Create(Written(other)),
    };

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
                return JsonNode.Parse(text, documentOptions: Forgiving);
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
        catch (YamlException ex)
        {
            throw new ConversionException(new("There is a mistake in line {0}.", ex.Start.Line), ex);
        }
        catch (TomlException ex)
        {
            throw new ConversionException(ex.Line is { } line ? new("There is a mistake in line {0}.", line) : Problems.Damaged, ex);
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
            text = writer.ToString();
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

/// <summary>Writes an Excel file: a zip with one small XML file for each sheet.</summary>
internal static class ExcelWriter
{
    /// <summary>Excel can't hold more in one cell.</summary>
    public const int MostLetters = 32_767;

    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static byte[] Write(IReadOnlyList<Tables.Sheet> sheets)
    {
        if (sheets.Any(sheet => sheet.Rows.Count > 1_048_576 || sheet.Rows.Any(row => row.Length > 16_384)))
            throw new ConversionException("The table is too large for Excel.");
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", $"""<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>{string.Concat(sheets.Select((_, i) => $"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"))}</Types>""");
            Add(zip, "_rels/.rels", $"""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="{Relations}/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
            var names = Names(sheets);
            Add(zip, "xl/workbook.xml", $"""<workbook xmlns="{Main}" xmlns:r="{Relations}"><sheets>{string.Concat(names.Select((name, i) => $"<sheet name=\"{Safe(name)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>"))}</sheets></workbook>""");
            Add(zip, "xl/_rels/workbook.xml.rels", $"""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">{string.Concat(sheets.Select((_, i) => $"<Relationship Id=\"rId{i + 1}\" Type=\"{Relations}/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>"))}<Relationship Id="rId{sheets.Count + 1}" Type="{Relations}/styles" Target="styles.xml"/></Relationships>""");
            // 1 is bold for the first row, 2 a day, 3 a day with a time.
            Add(zip, "xl/styles.xml", $"""<styleSheet xmlns="{Main}"><numFmts count="2"><numFmt numFmtId="164" formatCode="yyyy\-mm\-dd"/><numFmt numFmtId="165" formatCode="yyyy\-mm\-dd\ hh:mm:ss"/></numFmts><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border/></borders><cellStyleXfs count="1"><xf/></cellStyleXfs><cellXfs count="4"><xf/><xf fontId="1" applyFont="1"/><xf numFmtId="164" applyNumberFormat="1"/><xf numFmtId="165" applyNumberFormat="1"/></cellXfs></styleSheet>""");
            for (int i = 0; i < sheets.Count; i++)
            {
                using var writer = new StreamWriter(zip.CreateEntry($"xl/worksheets/sheet{i + 1}.xml", CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                WriteSheet(writer, sheets[i]);
            }
        }

        return file.ToArray();
    }

    private static void WriteSheet(StreamWriter writer, Tables.Sheet sheet)
    {
        writer.Write($"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="{Main}"><sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews><cols>""");
        int columns = sheet.Rows.Max(row => row.Length);
        for (int i = 0; i < columns; i++)
            writer.Write(string.Create(CultureInfo.InvariantCulture, $"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{Math.Clamp(sheet.Rows.Take(200).Max(row => i < row.Length ? Tables.Written(row[i]).Length : 0) + 2, 9, 60)}\" customWidth=\"1\"/>"));
        writer.Write("</cols><sheetData>");
        for (int r = 0; r < sheet.Rows.Count; r++)
        {
            writer.Write($"<row r=\"{r + 1}\">");
            for (int c = 0; c < sheet.Rows[r].Length; c++)
            {
                string place = $"{Letters(c)}{r + 1}", bold = r == 0 ? " s=\"1\"" : "";
                switch (Tables.Meant(sheet.Rows[r][c]))
                {
                    case null:
                        break;
                    case bool yes:
                        writer.Write($"<c r=\"{place}\"{bold} t=\"b\"><v>{(yes ? 1 : 0)}</v></c>");
                        break;
                    case var number when number is double or decimal or int or long:
                        writer.Write($"<c r=\"{place}\"{bold}><v>{((IFormattable)number).ToString(null, CultureInfo.InvariantCulture)}</v></c>");
                        break;
                    case DateTime { Year: >= 1901 } date:
                        writer.Write($"<c r=\"{place}\" s=\"{(date.TimeOfDay == TimeSpan.Zero ? 2 : 3)}\"><v>{date.ToOADate().ToString(CultureInfo.InvariantCulture)}</v></c>");
                        break;
                    case var other:
                        string text = Tables.Written(other);
                        writer.Write($"<c r=\"{place}\"{bold} t=\"inlineStr\"><is><t xml:space=\"preserve\">{Safe(text.Length > MostLetters ? text[..MostLetters] : text)}</t></is></c>");
                        break;
                }
            }

            writer.Write("</row>");
        }

        writer.Write("</sheetData></worksheet>");
    }

    private static List<string> Names(IReadOnlyList<Tables.Sheet> sheets)
    {
        var names = new List<string>();
        foreach (var sheet in sheets)
        {
            string clean = string.Concat(sheet.Name.Where(letter => letter is not ('[' or ']' or ':' or '*' or '?' or '/' or '\\'))).Trim('\'', ' ');
            clean = clean.Length == 0 ? "Sheet" : clean.Length > 28 ? clean[..28] : clean;
            string unique = clean;
            for (int i = 2; names.Contains(unique, StringComparer.OrdinalIgnoreCase); i++)
                unique = clean + i.ToString(CultureInfo.InvariantCulture);
            names.Add(unique);
        }

        return names;
    }

    private static string Letters(int column) => column < 26 ? ((char)('A' + column)).ToString() : Letters(column / 26 - 1) + (char)('A' + column % 26);

    private static string Safe(string text)
    {
        var safe = new StringBuilder(text.Length + 16);
        for (int i = 0; i < text.Length; i++)
        {
            char letter = text[i];
            if (char.IsHighSurrogate(letter) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                safe.Append(letter).Append(text[++i]);
            else if (System.Xml.XmlConvert.IsXmlChar(letter))
                safe.Append(letter switch { '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", '"' => "&quot;", '\r' => "&#13;", _ => letter.ToString() });
        }

        return safe.ToString();
    }

    private static void Add(ZipArchive zip, string name, string content)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
        writer.Write("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" + content);
    }
}
