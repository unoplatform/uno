using System;
using System.Collections.Generic;
using System.Text;
using Android.App;
using Android.Content;
using Android.Hardware;
using Android.OS;
using Java.Lang;

namespace Uno.Devices.Sensors.Helpers
{
	internal static class SensorHelpers
	{
		public const uint UiReportingInterval = 60;

		public static DateTimeOffset SystemBootDateTimeOffset =>
			DateTimeOffset.Now.AddMilliseconds(-SystemClock.ElapsedRealtime());

		public static DateTimeOffset TimestampToDateTimeOffset(long timestamp)
		{
			return DateTimeOffset.Now
				.AddMilliseconds(-SystemClock.ElapsedRealtime())
				.AddMilliseconds(timestamp / 1000000.0);
		}

		public static SensorManager GetSensorManager() =>
			Application.Context.GetSystemService(Context.SensorService) as SensorManager;

#nullable enable
		/// <summary>
		/// Copies the values of a sensor event into a managed array.
		/// </summary>
		/// <remarks>
		/// Use this instead of indexing <see cref="SensorEvent.Values"/>. That property returns a Java array wrapper
		/// whose indexer does not keep the wrapper alive during its JNI call, so on CoreCLR the GC bridge can replace
		/// the wrapper's JNI reference mid-read and crash the process (https://github.com/dotnet/android/issues/13759).
		/// </remarks>
		public static float[]? CopyValues(SensorEvent sensorEvent)
		{
			if (sensorEvent.Values is not { } values)
			{
				return null;
			}

			var copy = new float[values.Count];
			values.CopyTo(copy, 0);

			// The wrapper must stay reachable until the JNI reads above have returned.
			GC.KeepAlive(values);

			return copy;
		}
#nullable restore
	}
}
