using System.Globalization;

namespace Windows.Globalization
{
	public partial class Language
	{
		// CultureInfo.Name is empty for the invariant culture (for example with InvariantGlobalization),
		// but WinUI always reports a language tag, so fall back to en-US as ApplicationLanguages does.
		public static string CurrentInputMethodLanguageTag => GetTag(CultureInfo.CurrentCulture.Name);

		// Changing the input method language is not supported, as on Android and iOS.
		public static bool TrySetInputMethodLanguageTag(string languageTag) => false;

		private static string GetTag(string cultureName)
			=> string.IsNullOrEmpty(cultureName) ? "en-US" : cultureName;
	}
}
