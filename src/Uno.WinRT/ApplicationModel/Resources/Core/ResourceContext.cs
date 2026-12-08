#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using Windows.Foundation.Collections;
using Windows.Globalization;

namespace Windows.ApplicationModel.Resources.Core;

public partial class ResourceContext
{
	private const string LanguageQualifier = "Language";
	private const string LayoutDirectionQualifier = "LayoutDirection";

	private IReadOnlyList<string>? _languages;
	private StringMap? _qualifierValues;

	public ResourceContext()
	{
	}

	public IReadOnlyList<string> Languages
	{
		get => _languages ?? ApplicationLanguages.Languages;
		set
		{
			_languages = value;
			_qualifierValues = null;
		}
	}

	public IObservableMap<string, string> QualifierValues
	{
		get => (_qualifierValues ??= CreateQualifierValues())!;
	}

	private StringMap CreateQualifierValues()
	{
		var language = Languages is { Count: > 0 } languages ? languages[0] : CultureInfo.CurrentUICulture.Name;
		var isRtl = TryGetCulture(language)?.TextInfo.IsRightToLeft == true;

		var values = new StringMap();
		values[LanguageQualifier] = language;
		values[LayoutDirectionQualifier] = isRtl ? "RTL" : "LTR";
		return values;
	}

	// TODO Uno: the context is neither view- nor UIContext-specific; each call returns a new snapshot.
	public static ResourceContext GetForCurrentView() => new();

	public static ResourceContext GetForViewIndependentUse() => new();

	public static ResourceContext GetForUIContext(global::Windows.UI.UIContext context) => new();

	private static CultureInfo? TryGetCulture(string name)
	{
		try
		{
			return CultureInfo.GetCultureInfo(name);
		}
		catch (CultureNotFoundException)
		{
			return null;
		}
	}
}
