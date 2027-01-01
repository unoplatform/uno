using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Microsoft.UI.Xaml.Media.Animation
{
	public partial struct RepeatBehavior : IEquatable<RepeatBehavior>, IFormattable
	{
		public static RepeatBehavior Forever => new RepeatBehavior() { Type = RepeatBehaviorType.Forever };

		private const string ForeverLiteral = "Forever";

		public RepeatBehavior(double count)
		{
			if (double.IsInfinity(count) ||
				double.IsNaN(count) ||
				count < 0)
			{
				throw new ArgumentOutOfRangeException(nameof(count), count, "The count must be a positive number, and not infinity or NaN.");
			}

			Type = RepeatBehaviorType.Count;
			Duration = default;
			Count = count;
		}

		public RepeatBehavior(TimeSpan duration)
		{
			if (duration < TimeSpan.Zero)
			{
				throw new ArgumentOutOfRangeException(nameof(duration), duration, "The duration must be positive.");
			}

			Type = RepeatBehaviorType.Duration;
			Duration = duration;
			Count = 0;
		}

		public double Count { get; set; }

		public TimeSpan Duration { get; set; }

		public RepeatBehaviorType Type { get; set; }

		public bool HasCount => Type == RepeatBehaviorType.Count;

		public bool HasDuration => Type == RepeatBehaviorType.Duration;

		internal bool ShouldRepeat(TimeSpan elapsed, int count)
			=> Type switch
			{
				RepeatBehaviorType.Count when !double.IsNaN(Count) => Count > count, // will return true if NaN (which is weird but a value accepted by UWP for a RepeatBehavior)
				RepeatBehaviorType.Duration => Duration > elapsed,
				RepeatBehaviorType.Forever => true,

				_ => false
			};

		// Only the field that its type uses is part of the value.
		public override int GetHashCode()
			=> Type switch
			{
				RepeatBehaviorType.Count => Count.GetHashCode(),
				RepeatBehaviorType.Duration => Duration.GetHashCode(),
				_ => Type.GetHashCode(),
			};

		public override bool Equals(object value)
			=> value is RepeatBehavior other && Equals(this, other);

		public bool Equals(RepeatBehavior repeatBehavior)
			=> Equals(this, repeatBehavior);

		public static bool operator ==(RepeatBehavior repeatBehavior1, RepeatBehavior repeatBehavior2)
			=> Equals(repeatBehavior1, repeatBehavior2);

		public static bool operator !=(RepeatBehavior repeatBehavior1, RepeatBehavior repeatBehavior2)
			=> !Equals(repeatBehavior1, repeatBehavior2);

		public static bool Equals(RepeatBehavior repeatBehavior1, RepeatBehavior repeatBehavior2)
			=> repeatBehavior1.Type == repeatBehavior2.Type
				&& repeatBehavior1.Type switch
				{
					RepeatBehaviorType.Count => repeatBehavior1.Count == repeatBehavior2.Count,
					RepeatBehaviorType.Duration => repeatBehavior1.Duration == repeatBehavior2.Duration,
					_ => true,
				};

		public override string ToString()
			=> ConvertToString(null, null);

		public string ToString(IFormatProvider formatProvider)
			=> ConvertToString(null, formatProvider);

		string IFormattable.ToString(string format, IFormatProvider formatProvider)
			=> ConvertToString(format, formatProvider);

		private string ConvertToString(string format, IFormatProvider formatProvider)
			=> Type switch
			{
				RepeatBehaviorType.Count => Count.ToString(format, formatProvider) + "x",
				RepeatBehaviorType.Duration => Duration.ToString(),
				RepeatBehaviorType.Forever => ForeverLiteral,

				_ => throw new NotSupportedException("This RepeatBehavior type is not supported.")
			};

		public static implicit operator RepeatBehavior(string str)
		{
			// TODO: move this part from runtime, to compile time in XamlCodeGenerator

			// valid syntax: // the 'Forever' and 'x' are case insensitive here
			// <object property="Forever"/>
			// <object property="iterationsx"/>
			// <object property="[days.]hours:minutes:seconds[.fractionalSeconds]"/>

			// RepeatBehaviorFromString ignores the spaces around the value, and before the 'x'.
			str = str?.Trim();

			if (str is null || str.Length == 0)
			{
			}
			else if (string.Equals(str, ForeverLiteral, StringComparison.InvariantCultureIgnoreCase))
			{
				return Forever;
			}
			else if (str.EndsWith('x') || str.EndsWith('X'))
			{
				if (double.TryParse(str.AsSpan(0, str.Length - 1).TrimEnd(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var count))
				{
					return new RepeatBehavior(count);
				}
			}
			else if (TimeSpan.TryParse(str, CultureInfo.InvariantCulture, out var duration)
				// uwp: negative time is acceptable at compilation, but will crash on Storyboard::Begin().
				// lets throw it early here?
				&& duration >= TimeSpan.Zero)
			{
				return new RepeatBehavior(duration);
			}

			throw new FormatException($"Failed to create a '{typeof(RepeatBehavior).FullName}' from the text '{str}'.");
		}
	}
}
