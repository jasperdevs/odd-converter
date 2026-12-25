using System.Runtime.CompilerServices;

namespace OddConverter.Tests;

internal static class OwnFolder
{
    /// <summary>Tests never see or change the settings and the parts of the app on this computer, and nobody hears them.</summary>
    [ModuleInitializer]
    internal static void Use()
    {
        Environment.SetEnvironmentVariable("ODDCONVERTER_DATA", Path.Combine(Path.GetTempPath(), "oddconverter-tests-data"));
        Environment.SetEnvironmentVariable("ODDCONVERTER_SILENT", "1");
    }
}
