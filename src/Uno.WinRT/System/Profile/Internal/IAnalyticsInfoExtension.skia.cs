#nullable enable

namespace Windows.System.Profile.Internal;

internal interface IAnalyticsInfoExtension
{
	UnoDeviceForm GetDeviceForm();

	/// <summary>The device family the OS reports (e.g. <c>Windows.Xbox</c>), or <see langword="null"/> to derive it.</summary>
	string? GetDeviceFamily() => null;
}
