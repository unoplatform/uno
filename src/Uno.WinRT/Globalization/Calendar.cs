#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Uno;
using _Calendar = global::System.Globalization.Calendar;

namespace Windows.Globalization
{
	public partial class Calendar
	{
		#region Static id parsing helpers
		internal static _Calendar GetCalendar(string calendar)
			=> FindCalendar(calendar) ?? throw new ArgumentException($"Unknown calendar {calendar}.", nameof(calendar));

		// Null for an unknown identifier, and for the lunar ones this doesn't map (all but Chinese).
		internal static _Calendar? FindCalendar(string calendar)
		{
			return calendar switch
			{
				CalendarIdentifiers.JulianValue => new global::System.Globalization.JulianCalendar(),
				CalendarIdentifiers.GregorianValue => new global::System.Globalization.GregorianCalendar(),
				CalendarIdentifiers.HebrewValue => new global::System.Globalization.HebrewCalendar(),
				CalendarIdentifiers.HijriValue => new global::System.Globalization.HijriCalendar(),
				CalendarIdentifiers.JapaneseValue => new global::System.Globalization.JapaneseCalendar(),
				CalendarIdentifiers.KoreanValue => new global::System.Globalization.KoreanCalendar(),
				CalendarIdentifiers.TaiwanValue => new global::System.Globalization.TaiwanCalendar(),
				CalendarIdentifiers.ThaiValue => new global::System.Globalization.ThaiBuddhistCalendar(),
				CalendarIdentifiers.UmAlQuraValue => new global::System.Globalization.UmAlQuraCalendar(),
				CalendarIdentifiers.PersianValue => new global::System.Globalization.PersianCalendar(),
				CalendarIdentifiers.ChineseLunarValue => new global::System.Globalization.ChineseLunisolarCalendar(),
				// Not supported by UWP as of 2019-05-23
				// https://docs.microsoft.com/en-us/uwp/api/windows.globalization.calendaridentifiers
				// case CalendarIdentifiers.VietnameseLunarValue: return new global::System.Globalization.VietnameseLunarCalendar();
				// case CalendarIdentifiers.TaiwanLunarValue: return new global::System.Globalization.TaiwanLunarCalendar();
				// case CalendarIdentifiers.KoreanLunarValue: return new global::System.Globalization.KoreanLunarCalendar();
				// case CalendarIdentifiers.JapaneseLunarValue: return new global::System.Globalization.JapaneseLunarCalendar();
				_ => null,
			};
		}

		internal static string GetCalendarSystem(_Calendar calendar)
		{
			return calendar switch
			{
				global::System.Globalization.JulianCalendar _ => CalendarIdentifiers.Julian,
				global::System.Globalization.GregorianCalendar _ => CalendarIdentifiers.Gregorian,
				global::System.Globalization.HebrewCalendar _ => CalendarIdentifiers.Hebrew,
				global::System.Globalization.HijriCalendar _ => CalendarIdentifiers.Hijri,
				global::System.Globalization.JapaneseCalendar _ => CalendarIdentifiers.Japanese,
				global::System.Globalization.KoreanCalendar _ => CalendarIdentifiers.Korean,
				global::System.Globalization.TaiwanCalendar _ => CalendarIdentifiers.Taiwan,
				global::System.Globalization.ThaiBuddhistCalendar _ => CalendarIdentifiers.Thai,
				global::System.Globalization.UmAlQuraCalendar _ => CalendarIdentifiers.UmAlQura,
				global::System.Globalization.PersianCalendar _ => CalendarIdentifiers.Persian,
				global::System.Globalization.ChineseLunisolarCalendar _ => CalendarIdentifiers.ChineseLunar,
				global::System.Globalization.TaiwanLunisolarCalendar _ => CalendarIdentifiers.TaiwanLunar,
				global::System.Globalization.KoreanLunisolarCalendar _ => CalendarIdentifiers.KoreanLunar,
				global::System.Globalization.JapaneseLunisolarCalendar _ => CalendarIdentifiers.JapaneseLunar,
				// Missing support in System.Globalization for VietnameseLunar calendar.
				// case CalendarIdentifiers.VietnameseLunar: return new global::System.Globalization.VietnameseLunarCalendar();
				_ => throw new ArgumentException($"Unknown calendar {calendar}.", nameof(calendar)),
			};
		}

		internal static string GetDefaultClock(CultureInfo culture)
			=> DeviceClock.GetClock(culture) ?? GetCultureClock(culture);

		// Like Windows, decide from the culture's time format ('h' is a 12-hour clock, 'H' a 24-hour one),
		// not from its formatted output, whose AM/PM designator varies by culture ("p.m.", "오후", ...).
		internal static string GetCultureClock(CultureInfo culture)
		{
			var format = culture.DateTimeFormat;
			var hourSpecifier = FindHourSpecifier(format.LongTimePattern) ?? FindHourSpecifier(format.ShortTimePattern);

			return hourSpecifier == 'h' ? ClockIdentifiers.TwelveHour : ClockIdentifiers.TwentyFourHour;
		}

		// Returns the first 'h' or 'H' of a custom format pattern, skipping quoted literals and escaped characters.
		private static char? FindHourSpecifier(string pattern)
		{
			for (var i = 0; i < pattern.Length; i++)
			{
				var c = pattern[i];
				if (c is '\'' or '"')
				{
					for (i++; i < pattern.Length && pattern[i] != c; i++)
					{
						if (pattern[i] == '\\')
						{
							i++;
						}
					}
				}
				else if (c == '\\')
				{
					i++;
				}
				else if (c is 'h' or 'H')
				{
					return c;
				}
			}

			return null;
		}

		// The calendar's language culture, formatting with the calendar system in use. As in WinRT, a language
		// that has no names for that calendar defers to one that has (Hebrew months in Hebrew for en-US).
		// DateTimeFormatter names its dates through it too.
		internal static CultureInfo ResolveFormatCulture(CultureInfo languageCulture, _Calendar calendar)
		{
			if (languageCulture.Calendar.GetType() == calendar.GetType())
			{
				return languageCulture;
			}

			var culture = languageCulture;
			var optionalCalendar = FindOptionalCalendar(culture, calendar.GetType());
			if (optionalCalendar is null && GetCalendarCultureName(calendar) is { } name)
			{
				try
				{
					culture = new CultureInfo(name);
					optionalCalendar = FindOptionalCalendar(culture, calendar.GetType());
				}
				catch (CultureNotFoundException)
				{
					// The platform lacks that culture: the Gregorian fallback below applies.
				}
			}

			if (optionalCalendar is null)
			{
				// Calendars on the Gregorian months (Julian, Thai, Korean, Taiwan) and those no culture formats with
				// (lunisolar) use the language's Gregorian names, as WinRT does ("January 2567" for en-US), rather
				// than its default calendar, which may not cover the date.
				culture = languageCulture;
				optionalCalendar = languageCulture.Calendar is global::System.Globalization.GregorianCalendar
					? null
					: FindOptionalCalendar(languageCulture, typeof(global::System.Globalization.GregorianCalendar));

				if (optionalCalendar is null)
				{
					return languageCulture;
				}
			}

			culture = (CultureInfo)culture.Clone();
			culture.DateTimeFormat.Calendar = optionalCalendar;
			return culture;
		}

		// As in WinRT, a language list names at least one language. Unlike WinRT, an empty language is accepted: it's
		// the invariant culture, which ApplicationLanguages gives under invariant globalization.
		internal static List<string> ToLanguageList(IEnumerable<string> languages)
		{
			var list = languages.ToList();
			return list.Count > 0 ? list : throw new ArgumentException("The language list is empty.", nameof(languages));
		}

		private static bool HasGregorianMonths(_Calendar calendar)
			=> calendar is global::System.Globalization.GregorianCalendar
				or global::System.Globalization.JulianCalendar
				or global::System.Globalization.JapaneseCalendar
				or global::System.Globalization.KoreanCalendar
				or global::System.Globalization.TaiwanCalendar
				or global::System.Globalization.ThaiBuddhistCalendar;

		private static _Calendar? FindOptionalCalendar(CultureInfo culture, Type calendarType)
		{
			foreach (var optionalCalendar in culture.OptionalCalendars)
			{
				if (optionalCalendar.GetType() == calendarType)
				{
					return optionalCalendar;
				}
			}

			return null;
		}

		private static string? GetCalendarCultureName(_Calendar calendar)
			=> calendar switch
			{
				global::System.Globalization.HebrewCalendar => "he-IL",
				global::System.Globalization.JapaneseCalendar => "ja-JP",
				global::System.Globalization.UmAlQuraCalendar or global::System.Globalization.HijriCalendar => "ar-SA",
				global::System.Globalization.PersianCalendar => "fa-IR",
				_ => null,
			};

		internal static string GetClock(string clock)
		{
			switch (clock)
			{
				case ClockIdentifiers.TwelveHourValue:
				case ClockIdentifiers.TwentyFourHourValue:
					return clock;

				default: throw new ArgumentException($"Unknown clock {clock}.", nameof(clock));
			}
		}
		#endregion

		private IReadOnlyList<string> _languages;
		private CultureInfo _resolvedCulture;
		private CultureInfo _formatCulture;
		private _Calendar _calendar;
		private TimeZoneInfo _timeZone;
		private string _clock;

		// This is needed to be WindowsFoundationDateTime rather than System.DateTimeOffset.
		// It's done this way to ensure that setting _time = someSystemDateTimeOffset will go through
		// the implicit conversion from WindowsFoundationDateTime to System.DateTimeOffset
		// Then retrieving the _time as System.DateTimeOffset will go through the opposite implicit conversion.
		private global::Windows.Foundation.WindowsFoundationDateTime _time;

		private DateTime DateTime => ((DateTimeOffset)_time).DateTime;

		// As in WinRT, names, the default calendar system and the default clock follow the calendar's languages;
		// CurrentCulture follows the user's regional format.
		public Calendar()
		{
			_languages = ApplicationLanguages.Languages;
			_resolvedCulture = ApplicationLanguages.ResolveCulture(_languages);
			_calendar = _resolvedCulture.Calendar;
			_formatCulture = _resolvedCulture;
			_timeZone = TimeZoneInfo.Local;
			_clock = GetDefaultClock(_resolvedCulture);
			_time = DateTimeOffset.Now;
		}

		public Calendar(IEnumerable<string> languages)
		{
			_languages = ToLanguageList(languages);
			_resolvedCulture = ApplicationLanguages.ResolveCulture(_languages);
			_calendar = _resolvedCulture.Calendar;
			_formatCulture = _resolvedCulture;
			_timeZone = TimeZoneInfo.Local;
			_clock = GetDefaultClock(_resolvedCulture);
			_time = DateTimeOffset.Now;
		}

		public Calendar(IEnumerable<string> languages, string calendar, string clock)
		{
			_languages = ToLanguageList(languages);
			_resolvedCulture = ApplicationLanguages.ResolveCulture(_languages);
			_calendar = GetCalendar(calendar);
			_formatCulture = ResolveFormatCulture(_resolvedCulture, _calendar);
			_timeZone = TimeZoneInfo.Local;
			_clock = GetClock(clock);
			_time = DateTimeOffset.Now;
		}

		[NotImplemented]
		public Calendar(IEnumerable<string> languages, string calendar, string clock, string timeZoneId) : this()
		{
			// timeZoneId are expected to follow the Olson code which is not easily accessible

			global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Windows.Globalization.Calendar", "Calendar.Calendar(IEnumerable<string> languages, string calendar, string clock, string timeZoneId)");

			// _languages = languages.ToList();
			//_calendar = GetCalendar(calendar);
			//_timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId); // <== this is not valid, as it expect the windows timezone id
			//_clock = GetClock(clock);
			//_time = new DateTimeOffset(DateTime.UtcNow, _timeZone.BaseUtcOffset);
		}

		private Calendar(IReadOnlyList<string> languages, CultureInfo resolvedCulture, CultureInfo formatCulture, _Calendar calendar, TimeZoneInfo timeZone, string clock, DateTimeOffset time)
		{
			_languages = languages;
			_resolvedCulture = resolvedCulture;
			_formatCulture = formatCulture;
			_calendar = calendar;
			_timeZone = timeZone;
			_clock = clock;
			_time = time;
		}

		public void CopyTo(Calendar other)
		{
			other._languages = _languages;
			other._resolvedCulture = _resolvedCulture;
			other._formatCulture = _formatCulture;
			other._calendar = _calendar;
			other._timeZone = _timeZone;
			other._clock = _clock;
			other._time = _time;
		}

		public Calendar Clone()
			=> new Calendar(_languages, _resolvedCulture, _formatCulture, _calendar, _timeZone, _clock, _time);

		#region Read / Write settings (_languages, _calendar, _clock, _timeZone)
		public string NumeralSystem
		{
			[NotImplemented]
			get => throw new global::System.NotImplementedException("The member string Calendar.NumeralSystem is not implemented in Uno.");
			[NotImplemented]
			set => global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Windows.Globalization.Calendar", "string Calendar.NumeralSystem");
		}

		public IReadOnlyList<string> Languages => _languages;

		public string ResolvedLanguage => _languages[0];

		public string GetCalendarSystem()
			=> GetCalendarSystem(_calendar);

		public void ChangeCalendarSystem(string value)
		{
			_calendar = GetCalendar(value);
			_formatCulture = ResolveFormatCulture(_resolvedCulture, _calendar);
		}

		public string GetClock()
			=> _clock;

		public void ChangeClock(string value)
			=> _clock = GetClock(value);

		[NotImplemented]
		public string GetTimeZone()
			=> throw new global::System.NotImplementedException("The member string Calendar.GetTimeZone() is not implemented in Uno.");

		[NotImplemented]
		public void ChangeTimeZone(string timeZoneId)
			=> global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Windows.Globalization.Calendar", "void Calendar.ChangeTimeZone(string timeZoneId)");
		#endregion

		#region Read / Write _time
		public int Era
		{
			get => _calendar.GetEra(DateTime);
			[NotImplemented]
			set => global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Windows.Globalization.Calendar", "int Calendar.Era");
		}

		public int Year
		{
			get => _calendar.GetYear(DateTime);
			set => AddYears(value - Year);
		}

		public int Month
		{
			get => _calendar.GetMonth(DateTime);
			set => AddMonths(value - Month);
		}

		public global::Windows.Globalization.DayOfWeek DayOfWeek => (global::Windows.Globalization.DayOfWeek)_calendar.GetDayOfWeek(DateTime);

		public int Day
		{
			get => _calendar.GetDayOfMonth(DateTime);
			set => AddDays(value - Day);
		}

		public int Hour
		{
			get
			{
				var hour = _calendar.GetHour(DateTime);

				if (_clock == ClockIdentifiers.TwelveHour)
				{
					if (hour == 0 || hour == 12)
					{
						return 12;
					}
					else if (hour > 12)
					{
						return hour - 12;
					}
				}

				// For 24-hour clock, or 12-hour clock with hour < 12
				return hour;
			}
			set
			{
				// Validate value against both 12-hour and 24-hour clock
				if (value < 0 || value >= 24)
				{
					throw new ArgumentException(nameof(value));
				}

				if (_clock == ClockIdentifiers.TwelveHour &&
					(value == 0 || value > 12))
				{
					throw new ArgumentException(nameof(value));
				}

				var twentyFourHourValue = value;

				if (_clock == ClockIdentifiers.TwelveHour)
				{
					if (Period == 1 && value == 12)
					{
						// 12 AM == 0
						twentyFourHourValue = 0;
					}
					else if (Period == 2 && value != 12)
					{
						// 12 PM == 12, 1 PM == 13, etc.
						twentyFourHourValue += 12;
					}
				}

				var currentHours = _calendar.GetHour(DateTime);
				AddHours(twentyFourHourValue - currentHours);
			}
		}

		public int Minute
		{
			get => _calendar.GetMinute(DateTime);
			set => AddMinutes(value - Minute);
		}

		public int Second
		{
			get => _calendar.GetSecond(DateTime);
			set => AddSeconds(value - Second);
		}

		public int Period
		{
			get => _clock == ClockIdentifiers.TwentyFourHour || _time.Hour < 12 ? 1 : 2;
			set
			{
				var currentPeriod = Period;
				if (value != currentPeriod)
				{
					if ((value <= 0 || value > 2) ||
						(value != 1 && _clock == ClockIdentifiers.TwentyFourHour))
					{
						throw new ArgumentException(nameof(value));
					}

					if (value == 1)
					{
						AddHours(-12);
					}
					else
					{
						AddHours(12);
					}
				}
			}
		}

		public int Nanosecond
		{
			get => (int)(_calendar.GetMilliseconds(DateTime) * 1000);
			set => AddNanoseconds(value - Nanosecond);
		}

		public void SetDateTime(global::System.DateTimeOffset value)
			=> _time = value;

		internal void SetDateTime(global::Windows.Foundation.WindowsFoundationDateTime value)
			=> _time = value;

		public void SetToNow()
			=> _time = DateTimeOffset.Now;

		internal void SetToday() // Useful helper not part of UWP contract
			=> _time = DateTime.Today;

		public void SetToMin()
		{
			// We add a Year to avoid issues with different calendars when used by CalendarView.
			// The problem happens when CalendarView calls SetToMin, then attempts to set either Day or Month to an earlier value.
			// This works in C++, but not in C# (due to the way .NET DateTimeOffset behaves)
			// So, we add a Year to the min date to avoid CalendarView from crashing.
			// Even though the extra year is, unfortunately, not correct, it's unlikely to badly affect anything.
			// NOTE: We need to add the extra year even if MinSupportedDateTime is not 01/01/0001.
			// For example, Japanese calendar min date is 08/09/1868. Then, CalendarView will attempt to change the month to 1
			// which will fail.
			var calendarMinSupportedDateTime = _calendar.MinSupportedDateTime.AddYears(1);

			_time = calendarMinSupportedDateTime;
		}

		public void SetToMax()
		{
			var calendarMaxSupportedDateTime = _calendar.MaxSupportedDateTime;
			if (calendarMaxSupportedDateTime == DateTime.MaxValue)
			{
				// Workaround for CalendarView crash when the local time zone is negative.
				// When the max supported date is 9999/12/31, it can cause issues if the local time zone
				// is negative (e.g., UTC - 5) because trying to convert that to local will overflow.
				// This is a known issue even in WinUI.
				// If SetToMax is called followed by GetDateTime, it will crash in WinUI.
				// The crash doesn't happen on the native side, so CalendarView usually works.
				// It happens when transitioning from the native Windows.Foundation.DateTime to System.DateTime.
				// So far, we only know of issues when MaxSupportedDateTime is DateTime.MaxValue.
				// If, in the future, we found similar issues with non-MaxValue date times, we could make this unconditional.
				calendarMaxSupportedDateTime = calendarMaxSupportedDateTime.AddYears(-1);
			}

			_time = calendarMaxSupportedDateTime;
		}

		public DateTimeOffset GetDateTime()
			=> _time;

		[NotImplemented]
		public void AddEras(int eras)
			=> global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Windows.Globalization.Calendar", "void Calendar.AddEras(int eras)");

		public void AddYears(int years)
			=> _time = _calendar.AddYears(DateTime, years);

		public void AddMonths(int months)
			=> _time = _calendar.AddMonths(DateTime, months);

		public void AddWeeks(int weeks)
			=> _time = _calendar.AddWeeks(DateTime, weeks);

		public void AddDays(int days)
			=> _time = _calendar.AddDays(DateTime, days);

		public void AddPeriods(int periods)
			=> AddHours((_clock == ClockIdentifiers.TwentyFourHour ? 24 : 12) * periods);

		public void AddHours(int hours)
			=> _time = _calendar.AddHours(DateTime, hours);

		public void AddMinutes(int minutes)
			=> _time = _calendar.AddMinutes(DateTime, minutes);

		public void AddSeconds(int seconds)
			=> _time = _calendar.AddSeconds(DateTime, seconds);

		public void AddNanoseconds(int nanoseconds)
			=> _time = _calendar.AddMilliseconds(DateTime, nanoseconds / 1000d);
		#endregion

		#region IComparable
		public int Compare(global::Windows.Globalization.Calendar other)
			=> _time.CompareTo(other._time);

		public int CompareDateTime(global::System.DateTimeOffset other)
			=> _time.CompareTo(other);
		#endregion

		public bool IsDaylightSavingTime
			=> TimeZoneInfo.Local.IsDaylightSavingTime(_time);

		public int NumberOfEras => _calendar.Eras.Length;
		public int NumberOfYearsInThisEra => LastYearInThisEra - FirstYearInThisEra;
		public int NumberOfMonthsInThisYear => _calendar.GetMonthsInYear(Year, Era);
		public int NumberOfDaysInThisMonth => _calendar.GetDaysInMonth(Year, Month, Era);
		public int NumberOfPeriodsInThisDay => _clock == ClockIdentifiers.TwentyFourHour ? 1 : 2;
		public int NumberOfHoursInThisPeriod => _clock == ClockIdentifiers.TwentyFourHour ? 24 : 12;
		public int NumberOfMinutesInThisHour => 60;
		public int NumberOfSecondsInThisMinute => 60;

		public int FirstEra => _calendar.Eras.First();
		// Note: MinSupportedDateTime is a System.DateTime whose .Year is the proleptic Gregorian
		// year. We must project it through the underlying calendar so the value is expressed in
		// the same era-year numbering as the Year property (e.g. Hebrew 5343, not Gregorian 1583).
		// Returning a Gregorian year here makes CalendarView decade math clamp to an out-of-range
		// value and throw when it is later assigned back via SetUnit.
		public int FirstYearInThisEra => _calendar.GetYear(_calendar.MinSupportedDateTime);
		public int FirstMonthInThisYear => 1;
		public int FirstDayInThisMonth => 1;
		public int FirstPeriodInThisDay => 1;
		public int FirstHourInThisPeriod => _clock == ClockIdentifiers.TwentyFourHour ? 0 : 12;
		public int FirstMinuteInThisHour => 0;
		public int FirstSecondInThisMinute => 0;

		public int LastEra => _calendar.Eras.Last();
		// See FirstYearInThisEra: project through the calendar so this is an era-year (e.g. Hebrew
		// 5999) rather than the proleptic Gregorian year (2239) of MaxSupportedDateTime.
		public int LastYearInThisEra => _calendar.GetYear(_calendar.MaxSupportedDateTime);
		public int LastMonthInThisYear => _calendar.GetMonthsInYear(Year);
		public int LastDayInThisMonth => _calendar.GetDaysInMonth(Year, Month, Era);
		public int LastPeriodInThisDay => _clock == ClockIdentifiers.TwentyFourHour ? 1 : 2;
		public int LastHourInThisPeriod => _clock == ClockIdentifiers.TwentyFourHour ? 23 : 11;
		public int LastMinuteInThisHour => 59;
		public int LastSecondInThisMinute => 59;

		[NotImplemented]
		public string EraAsString()
			=> throw new global::System.NotImplementedException("The member string Calendar.EraAsString() is not implemented in Uno.");

		[NotImplemented]
		public string EraAsString(int idealLength)
			=> throw new global::System.NotImplementedException("The member string Calendar.EraAsString(int idealLength) is not implemented in Uno.");

		// Date parts come from the calendar in use and are named through _formatCulture. Time parts read the language,
		// whose AM/PM designators WinRT keeps when another language names the calendar.
		public string YearAsString()
			=> Year.ToString(_formatCulture);

		public string YearAsTruncatedString(int remainingDigits)
			=> GetTruncatedYear(Year, remainingDigits, _formatCulture);

		// The last digits, zero-padded to the length as WinRT does: 2567 gives "67" and year 6 "06" for 2,
		// 2024 gives "002024" for 6.
		internal static string GetTruncatedYear(int year, int digits, CultureInfo culture)
		{
			var text = year.ToString(new string('0', digits), culture);
			return text.Length > digits ? text.Substring(text.Length - digits) : text;
		}

		public string YearAsPaddedString(int minDigits)
			=> Year.ToString(new string('0', minDigits), _formatCulture);

		internal string MonthAsFullString()
			=> MonthAsString();

		public string MonthAsString()
			=> GetMonthName();

		public string MonthAsString(int idealLength)
			=> GetMonthName();

		public string MonthAsSoloString()
			=> GetMonthName();
		public string MonthAsSoloString(int idealLength)
			=> GetMonthName();

		private string GetMonthName()
			=> GetMonthName(DateTime, _calendar, _formatCulture, abbreviated: true);

		// The month of the date in the calendar in use, named through ResolveFormatCulture's culture. Formatting
		// the date, rather than naming its month number, keeps the Hebrew leap months (Adar I, Adar II).
		// A date's month: in a date, the form the language gives it there ("15 января" for ru-RU), which is what
		// DateTimeFormatter's {month.full} and {month.abbreviated} give, otherwise on its own ("январь").
		internal static string GetMonthName(DateTime date, _Calendar calendar, CultureInfo formatCulture, bool abbreviated, bool inDate = false)
		{
			var format = formatCulture.DateTimeFormat;
			if (calendar is global::System.Globalization.JulianCalendar)
			{
				// Julian months are the Gregorian ones, by number.
				var names = (abbreviated, inDate) switch
				{
					(false, false) => format.MonthNames,
					(true, false) => format.AbbreviatedMonthNames,
					(false, true) => format.MonthGenitiveNames,
					(true, true) => format.AbbreviatedMonthGenitiveNames,
				};

				return names[calendar.GetMonth(date) - 1];
			}

			if (format.Calendar.GetType() != calendar.GetType() && !HasGregorianMonths(calendar))
			{
				// No culture here names this calendar's months (Chinese lunar), so the culture's Gregorian names
				// would name another month. WinRT writes the month's number too ("13月").
				return calendar.GetMonth(date).ToString(formatCulture);
			}

			if (inDate)
			{
				// .NET takes the in-date form when the format has a day, and the culture's calendar keeps its own
				// months (Hebrew leap years).
				var text = date.ToString(abbreviated ? "d'\u0001'MMM" : "d'\u0001'MMMM", formatCulture);
				return text.Substring(text.IndexOf('\u0001') + 1);
			}

			return date.ToString(abbreviated ? "MMM" : "MMMM", formatCulture);
		}

		public string MonthAsNumericString()
			=> Month.ToString(_formatCulture);

		public string MonthAsPaddedNumericString(int minDigits)
			=> Month.ToString(new string('0', minDigits), _formatCulture);

		public string DayAsString()
			=> Day.ToString(_formatCulture);

		public string DayAsPaddedString(int minDigits)
			=> Day.ToString(new string('0', minDigits), _formatCulture);

		public string DayOfWeekAsString()
			=> _formatCulture.DateTimeFormat.GetDayName(_calendar.GetDayOfWeek(DateTime));

		internal string DayOfWeekAsFullString()
			=> DayOfWeekAsString();

		public string DayOfWeekAsString(int idealLength)
			=> _formatCulture.DateTimeFormat.GetAbbreviatedDayName(_calendar.GetDayOfWeek(DateTime));

		public string DayOfWeekAsSoloString()
			=> _formatCulture.DateTimeFormat.GetDayName(_calendar.GetDayOfWeek(DateTime));

		public string DayOfWeekAsSoloString(int idealLength)
			=> _formatCulture.DateTimeFormat.GetDayName(_calendar.GetDayOfWeek(DateTime));

		public string PeriodAsString()
			=> GetPeriodDesignator();

		public string PeriodAsString(int idealLength)
			=> GetPeriodDesignator();

		// Empty with a 24-hour clock, as in WinRT.
		private string GetPeriodDesignator()
			=> _clock == ClockIdentifiers.TwentyFourHour
				? string.Empty
				: DateTime.Hour < 12 ? _resolvedCulture.DateTimeFormat.AMDesignator : _resolvedCulture.DateTimeFormat.PMDesignator;

		public string HourAsString()
			=> Hour.ToString(_resolvedCulture);

		public string HourAsPaddedString(int minDigits)
			=> Hour.ToString(new string('0', minDigits), _resolvedCulture);

		public string MinuteAsString()
			=> _time.Minute.ToString(_resolvedCulture);

		public string MinuteAsPaddedString(int minDigits)
			=> _time.Minute.ToString(new string('0', minDigits), _resolvedCulture);

		public string SecondAsString()
			=> _time.Second.ToString(_resolvedCulture);

		public string SecondAsPaddedString(int minDigits)
			=> _time.Second.ToString(new string('0', minDigits), _resolvedCulture);

		public string NanosecondAsString()
			=> (_time.Millisecond * 1000).ToString(_resolvedCulture);

		public string NanosecondAsPaddedString(int minDigits)
			=> (_time.Millisecond * 1000).ToString(new string('0', minDigits), _resolvedCulture);

		public string TimeZoneAsString()
			=> _time.ToString("z", _resolvedCulture);

		public string TimeZoneAsString(int idealLength)
			=> _time.ToString("zz", _resolvedCulture);

		public static implicit operator DateTimeOffset(Calendar c)
		{
			return c.GetDateTime();
		}
		public static implicit operator Calendar(DateTimeOffset dto)
		{
			var calendar = new Calendar();
			calendar.SetDateTime(dto);
			return calendar;
		}
	}
}
