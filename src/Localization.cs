using System;
using System.Globalization;

namespace ScreenSplitMirror
{
    /// <summary>
    /// Lightweight runtime localization. The visible UI follows the Windows
    /// display language; there are no external resource files to lose on copy.
    /// </summary>
    internal static class Localization
    {
        public static readonly bool IsChinese = ResolveChinese();

        public static readonly string ControlWindowTitle = "ScreenSplitMirror Control";

        public static string T(string chinese, string english)
        {
            return IsChinese ? chinese : english;
        }

        public static string Format(string chineseFormat, string englishFormat, params object[] args)
        {
            return string.Format(IsChinese ? chineseFormat : englishFormat, args);
        }

        private static bool ResolveChinese()
        {
            string overridden = Environment.GetEnvironmentVariable("SCREENSPLITMIRROR_UI_LANGUAGE");
            if (!string.IsNullOrEmpty(overridden))
            {
                return overridden.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
            }
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals(
                "zh",
                StringComparison.OrdinalIgnoreCase);
        }
    }
}
