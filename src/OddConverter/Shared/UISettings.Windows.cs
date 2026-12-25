using System.Runtime.InteropServices;

// OddSnap's Theme.Windows.cs asks Windows for its colors through these types. They usually come from a file of 25 MB,
// a fifth of the download, for the whole Windows Runtime. This is the one call that is needed.
namespace Windows.UI
{
    public struct Color
    {
        public byte A, R, G, B;
    }
}

namespace Windows.UI.ViewManagement
{
    /// <summary>With the numbers of Windows.</summary>
    public enum UIColorType
    {
        Background, Foreground, AccentDark3, AccentDark2, AccentDark1, Accent, AccentLight1, AccentLight2, AccentLight3,
    }

    public sealed unsafe class UISettings
    {
        private const string Name = "Windows.UI.ViewManagement.UISettings";

        /// <summary>For pictures of the app, which should not depend on whose computer makes them.</summary>
        internal static Func<UIColorType, Color>? Instead { get; set; }

        public Color GetColorValue(UIColorType type)
        {
            if (Instead is not null)
                return Instead(type);
            Marshal.ThrowExceptionForHR(WindowsCreateString(Name, Name.Length, out var name));
            void* settings = null, colors = null;
            try
            {
                Marshal.ThrowExceptionForHR(RoActivateInstance(name, out settings));
                var id = new Guid("03021be4-5254-4781-8194-5168f7d06d7b"); // IUISettings3
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface((nint)settings, in id, out nint found));
                colors = (void*)found;
                Color color;
                // After the three of IUnknown and the three of IInspectable, its first own one.
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<void*, UIColorType, Color*, int>)(*(void***)colors)[6])(colors, type, &color));
                return color;
            }
            finally
            {
                if (colors != null)
                    Marshal.Release((nint)colors);
                if (settings != null)
                    Marshal.Release((nint)settings);
                _ = WindowsDeleteString(name);
            }
        }

        [DllImport("combase.dll", CharSet = CharSet.Unicode)]
        private static extern int WindowsCreateString(string text, int length, out nint made);

        [DllImport("combase.dll")]
        private static extern int WindowsDeleteString(nint text);

        [DllImport("combase.dll")]
        private static extern int RoActivateInstance(nint name, out void* made);
    }
}
