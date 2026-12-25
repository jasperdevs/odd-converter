using System.Net;
using System.Net.Http;
using System.Text.Json;
using OddConverter.Engine;
using OddSnap.Services;
using Velopack;
using Velopack.Sources;
using Message = OddConverter.Engine.Message;

namespace OddConverter.Services;

/// <summary>New versions, from the releases on GitHub. Velopack downloads them and puts them in place.</summary>
internal static class Updates
{
    private static UpdateManager? _manager;
    private static UpdateInfo? _found;
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>What the settings say about it, in English.</summary>
    public static Message Status { get; private set; } = "";

    /// <summary>The version that is ready, and only waits for a restart.</summary>
    public static string? Ready { get; private set; }

    public static bool IsWorking { get; private set; }

    /// <summary>Called on any thread.</summary>
    public static event Action? Changed;

    /// <summary>Not for a copy that nobody installed, like one from a package manager or a build folder.</summary>
    public static bool CanUpdate
    {
        get
        {
            try { return (_manager ??= new UpdateManager(new SimpleWebSource(Environment.GetEnvironmentVariable("ODDCONVERTER_UPDATES") is { Length: > 0 } test ? test : Links.LatestFiles))).IsInstalled; }
            catch (Exception ex)
            {
                Log.Warning("updates", ex.Message);
                return false;
            }
        }
    }

    /// <summary>Only looks whether there is a newer version, and says which.</summary>
    public static async Task<string?> FindAsync()
    {
        try
        {
            if (CanUpdate && await _manager!.CheckForUpdatesAsync().ConfigureAwait(false) is { } found)
                return found.TargetFullRelease.Version.ToString();
            Set("You have the newest version.");
        }
        catch (Exception ex)
        {
            Log.Error("updates", ex);
            Set("The update did not work. Check your connection and try again.");
        }

        return null;
    }

    /// <summary>Looks for a newer version and downloads it.</summary>
    public static async Task CheckAsync()
    {
        if (!CanUpdate || !await Gate.WaitAsync(0).ConfigureAwait(false))
            return;
        try
        {
            Set("Checking for updates...", working: true);
            _found = await _manager!.CheckForUpdatesAsync().ConfigureAwait(false);
            if (_found is null)
            {
                Set("You have the newest version.");
                return;
            }

            string version = _found.TargetFullRelease.Version.ToString();
            Set(new("Downloading version {0}...", version), working: true);
            await _manager.DownloadUpdatesAsync(_found).ConfigureAwait(false);
            Ready = version;
            Set(new("Version {0} is ready.", version));
        }
        catch (Exception ex)
        {
            Log.Error("updates", ex);
            Set("The update did not work. Check your connection and try again.");
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Puts the new version in place and starts it.</summary>
    public static void Restart()
    {
        // Putting it in place ends everything that runs from this folder, and that may be a script that converts files.
        if (Unfinished.IsAnyoneBusy(AppPaths.Data))
            Set("OddConverter is still converting in a terminal. Try again when it is done.");
        else if (_found is not null)
            _manager?.ApplyUpdatesAndRestart(_found);
    }

    /// <summary>Puts the new version in place after OddConverter was closed.</summary>
    public static void ApplyOnExit()
    {
        try
        {
            if (Ready is not null && _found is not null && !Unfinished.IsAnyoneBusy(AppPaths.Data))
                _manager?.WaitExitThenApplyUpdates(_found, silent: true, restart: false);
        }
        catch (Exception ex)
        {
            Log.Error("updates.exit", ex);
        }
    }

    private static void Set(Message status, bool working = false)
    {
        (Status, IsWorking) = (status, working);
        Changed?.Invoke();
    }

    /// <summary>What changed in this version, as its release on GitHub says it. Empty when it says nothing.</summary>
    public static async Task<IReadOnlyList<ReleaseNote>> LoadNotesAsync(string version)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 2 << 20 };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("OddConverter");
        using var response = await http.GetAsync(Links.Notes + version).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return [];
        response.EnsureSuccessStatusCode();
        using var release = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
        return ReleaseNotes.Parse(release.RootElement.GetProperty("body").GetString() ?? "");
    }
}
