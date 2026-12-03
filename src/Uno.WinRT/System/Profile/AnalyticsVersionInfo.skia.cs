using System;

namespace Windows.System.Profile;

public partial class AnalyticsVersionInfo
{
	partial void Initialize()
	{
		DeviceFamily = AnalyticsInfo.GetDeviceFamily() ?? $"{Environment.OSVersion.Platform}.{AnalyticsInfo.DeviceForm}";
	}
}
