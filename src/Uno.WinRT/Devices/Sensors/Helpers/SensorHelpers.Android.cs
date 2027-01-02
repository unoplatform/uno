using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Android.App;
using Android.Content;
using Android.Hardware;
using Android.OS;
using Android.Runtime;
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
			var values = sensorEvent.Values;
			if (values is not IJavaObject javaValues)
			{
				// Not backed by a Java array, so there is no JNI reference to keep alive.
				return values?.ToArray();
			}

			// One bulk JNI read; JavaArray<T>.CopyTo converts element by element through a temporary array.
			var copy = new float[values.Count];
			JNIEnv.CopyArray(javaValues.Handle, copy);

			// The wrapper must stay reachable until the JNI reads above have returned.
			GC.KeepAlive(values);

			return copy;
		}
#nullable restore
	}
}
