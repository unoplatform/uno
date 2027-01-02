using System;
using System.Globalization;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Storage;

namespace Uno.UI.Tests.Windows_Storage;

[UITestClass]
public class Given_DataTypeSerializer
{
	[TestMethod]
	public void When_Null_Deserialize()
	{
		// Arrange
		string value = null;

		// Act
		var result = DataTypeSerializer.Deserialize(value);

		// Assert
		Assert.IsNull(result);
	}

	[TestMethod]
	public void When_Valid_Deserialize()
	{
		// Arrange
		string value = "System.Int32:42";

		// Act
		var result = DataTypeSerializer.Deserialize(value);

		// Assert
		Assert.AreEqual(42, result);
	}

	[TestMethod]
	public void When_Deserialize_Then_ReturnNull()
	{
		// Arrange
		string value = "System.Int32";

		// Act
		var result = DataTypeSerializer.Deserialize(value);

		// Assert
		Assert.IsNull(result);
	}

	[TestMethod]
	public void When_Invalid_Value_Valid_Type_Deserialize()
	{
		// Arrange
		string value = "System.Int32:invalid";

		// Act
		var result = DataTypeSerializer.Deserialize(value);

		// Assert
		Assert.IsNull(result);
	}

	[TestMethod]
	public void When_Type_Is_Not_One_Serialize_Writes()
	{
		// Arrange
		string value = "System.Diagnostics.Process, System.Diagnostics.Process:1";

		// Act
		var result = DataTypeSerializer.Deserialize(value);

		// Assert
		Assert.IsNull(result);
	}

	[TestMethod]
	public void When_Every_Supported_Value_Round_Trips()
	{
		object[] values =
		[
			true, (byte)1, 'c', 1.5d, (short)-2, -3, -4L, 1.5f, "text", "with:colon", "", (ushort)5, 6u, 7ul,
			Guid.Parse("123e4567-e89b-12d3-a456-426655440000"),
			TimeSpan.FromMinutes(1),
			new DateTimeOffset(2022, 1, 1, 0, 0, 0, TimeSpan.FromHours(2)),
		];

		foreach (var value in values)
		{
			Assert.AreEqual(value, DataTypeSerializer.Deserialize(DataTypeSerializer.Serialize(value)));
		}
	}

	[TestMethod]
	public void When_Value_No_Separator()
	{
		// Arrange
		string value = "I don't contain the separator";

		// Act
		var result = DataTypeSerializer.Deserialize(value);

		// Assert
		Assert.IsNull(result);
	}

	[TestMethod]
	public void When_DateTimeOffset_Deserialize()
	{
		// Arrange
		string value = "System.DateTimeOffset:2022-01-01T00:00:00+00:00";

		// Act
		var result = DataTypeSerializer.Deserialize(value);

		// Assert
		Assert.AreEqual(new DateTimeOffset(2022, 1, 1, 0, 0, 0, TimeSpan.Zero), result);
	}

	[TestMethod]
	public void When_Guid_Deserialize()
	{
		// Arrange
		string value = "System.Guid:123e4567-e89b-12d3-a456-426655440000";

		// Act
		var result = DataTypeSerializer.Deserialize(value);

		// Assert
		Assert.AreEqual(new Guid("123e4567-e89b-12d3-a456-426655440000"), result);
	}

	[TestMethod]
	public void When_TimeSpan_Deserialize()
	{
		// Arrange
		string value = "System.TimeSpan:00:01:00";

		// Act
		var result = DataTypeSerializer.Deserialize(value);

		// Assert
		Assert.AreEqual(TimeSpan.FromMinutes(1), result);
	}

	[TestMethod]
	public void When_DateTimeOffset_Has_Fraction_Of_A_Second()
	{
		var value = new DateTimeOffset(2024, 2, 29, 12, 30, 45, TimeSpan.FromHours(1)).AddTicks(1234567);

		Assert.AreEqual(value, DataTypeSerializer.Deserialize(DataTypeSerializer.Serialize(value)));
	}

	[TestMethod]
	public void When_DateTimeOffset_Was_Written_By_A_Previous_Version()
	{
		var result = DataTypeSerializer.Deserialize("System.DateTimeOffset:02/29/2024 12:30:45 +01:00");

		Assert.AreEqual(new DateTimeOffset(2024, 2, 29, 12, 30, 45, TimeSpan.FromHours(1)), result);
	}

	[TestMethod]
	public void When_Foundation_Value_Round_Trips()
	{
		object[] values =
		[
			new Windows.Foundation.Point(0, 0),
			new Windows.Foundation.Point(43.5, -42.25),
			new Windows.Foundation.Size(0, 0),
			new Windows.Foundation.Size(42.5, 43),
			Windows.Foundation.Size.Empty,
			new Windows.Foundation.Rect(0, 0, 0, 0),
			new Windows.Foundation.Rect(1.5, -2, 3, 4.25),
			Windows.Foundation.Rect.Empty,
			new Uri("https://platform.uno/docs?a=b:c"),
			new Uri("https://platform.uno/a%20b/trailing%20"),
			new Uri("relative/path", UriKind.Relative),
			new Uri("/rooted/path", UriKind.Relative),
		];

		foreach (var value in values)
		{
			Assert.AreEqual(value, DataTypeSerializer.Deserialize(DataTypeSerializer.Serialize(value)), value.ToString());
		}
	}

	[TestMethod]
	[DataRow("en-US")]
	[DataRow("de-DE")]
	public void When_Foundation_Value_Has_A_Fixed_Stored_Form(string culture)
	{
		// The text is persisted, so it must follow neither ToString() nor the current culture.
		(object Value, string Stored)[] cases =
		[
			(new Windows.Foundation.Point(1.5, -2.25), "Windows.Foundation.Point:1.5,-2.25"),
			(new Windows.Foundation.Size(1.5, 2), "Windows.Foundation.Size:1.5,2"),
			(Windows.Foundation.Size.Empty, "Windows.Foundation.Size:-Infinity,-Infinity"),
			(new Windows.Foundation.Rect(1.5, -2, 3, 4.25), "Windows.Foundation.Rect:1.5,-2,3,4.25"),
			(Windows.Foundation.Rect.Empty, "Windows.Foundation.Rect:Empty."),
		];

		WithCulture(culture, () =>
		{
			foreach (var (value, stored) in cases)
			{
				Assert.AreEqual(stored, DataTypeSerializer.Serialize(value));
				Assert.AreEqual(value, DataTypeSerializer.Deserialize(stored), stored);
			}
		});
	}

	[TestMethod]
	[DataRow("en-US")]
	[DataRow("de-DE")]
	public void When_Foundation_Value_Was_Written_By_A_Previous_Version(string culture)
	{
		(string Stored, object Value)[] cases =
		[
			("Windows.Foundation.Point:1.5,2", new Windows.Foundation.Point(1.5, 2)),
			// Up to 6.x
			("Windows.Foundation.Point:[1.5, 2]", new Windows.Foundation.Point(1.5, 2)),
			("Windows.Foundation.Size:3,4.5", new Windows.Foundation.Size(3, 4.5)),
			("Windows.Foundation.Size:-Infinity,-Infinity", Windows.Foundation.Size.Empty),
			("Windows.Foundation.Rect:1,2,3,4.5", new Windows.Foundation.Rect(1, 2, 3, 4.5)),
			("Windows.Foundation.Rect:Empty.", Windows.Foundation.Rect.Empty),
			// Up to 5.0
			("Windows.Foundation.Rect:Infinity,Infinity,-Infinity,-Infinity", Windows.Foundation.Rect.Empty),
			("System.Uri:http://www.microsoft.com/", new Uri("http://www.microsoft.com")),
		];

		WithCulture(culture, () =>
		{
			foreach (var (stored, value) in cases)
			{
				Assert.AreEqual(value, DataTypeSerializer.Deserialize(stored), stored);
			}
		});
	}

	private static void WithCulture(string culture, Action action)
	{
		var previousCulture = CultureInfo.CurrentCulture;

		try
		{
			CultureInfo.CurrentCulture = new CultureInfo(culture);
			action();
		}
		finally
		{
			CultureInfo.CurrentCulture = previousCulture;
		}
	}

	[TestMethod]
	public void When_Foundation_Value_Is_Malformed()
	{
		Assert.IsNull(DataTypeSerializer.Deserialize("Windows.Foundation.Point:1"));
		Assert.IsNull(DataTypeSerializer.Deserialize("Windows.Foundation.Rect:1,2,three,4"));
		Assert.IsNull(DataTypeSerializer.Deserialize("Windows.Foundation.Size:"));
	}

	[TestMethod]
	public void When_Null_Serialize()
	{
		// Arrange
		object value = null;

		// Act & Assert
		Assert.ThrowsExactly<ArgumentNullException>(() => DataTypeSerializer.Serialize(value));
	}

	[TestMethod]
	public void When_Unsupported_Type_Serialize()
	{
		// Arrange
		object value = new StringBuilder();

		// Act & Assert
		Assert.ThrowsExactly<NotSupportedException>(() => DataTypeSerializer.Serialize(value));
	}

	[TestMethod]
	public void When_Int_RoundTrip_Then_TypeIsPreserved()
	{
		var result = DataTypeSerializer.Deserialize(DataTypeSerializer.Serialize(3));

		Assert.IsInstanceOfType<int>(result);
		Assert.AreEqual(3, result);
	}

	[TestMethod]
	public void When_Supported_Type_Serialize()
	{
		// Arrange
		object value = 42;

		// Act
		var result = DataTypeSerializer.Serialize(value);

		// Assert
		Assert.AreEqual("System.Int32:42", result);
	}

	[TestMethod]
	public void When_Value_Contains_Separator_But_No_Type()
	{
		// Arrange
		string value = "IContain:But does not mean a type";

		// Act
		var result = DataTypeSerializer.Deserialize(value);

		// Assert
		Assert.IsNull(result);
	}

	[TestMethod]
	public void When_ApplicationDataCompositeValue_Deserialize()
	{
		// Arrange
		string value = "Windows.Storage.ApplicationDataCompositeValue:{\"key\":\"System.String:value\"}";

		// Act
		var result = DataTypeSerializer.Deserialize(value);

		// Assert
		Assert.IsInstanceOfType(result, typeof(ApplicationDataCompositeValue));
		var compositeValue = (ApplicationDataCompositeValue)result;
		Assert.AreEqual("value", compositeValue["key"]);
	}

	[TestMethod]
	public void When_ApplicationDataCompositeValue_Serialize()
	{
		// Arrange
		var value = new ApplicationDataCompositeValue
		{
			["key"] = "value"
		};

		// Act
		var result = DataTypeSerializer.Serialize(value);

		// Assert
		Assert.AreEqual("Windows.Storage.ApplicationDataCompositeValue:{\"key\":\"System.String:value\"}", result);
	}

	[TestMethod]
	public void When_ApplicationDataCompositeValue_Nested_Serialize()
	{
		// Arrange
		var value = new ApplicationDataCompositeValue
		{
			["key"] = new ApplicationDataCompositeValue
			{
				["nested"] = "value"
			}
		};

		// Act
		var result = DataTypeSerializer.Serialize(value);

		// Assert
		Assert.AreEqual("Windows.Storage.ApplicationDataCompositeValue:{\"key\":\"Windows.Storage.ApplicationDataCompositeValue:{\\u0022nested\\u0022:\\u0022System.String:value\\u0022}\"}", result);
	}

	[TestMethod]
	public void When_ApplicationDataCompositeValue_Nested_Deserialize()
	{
		// Arrange
		string value = "Windows.Storage.ApplicationDataCompositeValue:{\"key\":\"Windows.Storage.ApplicationDataCompositeValue:{\\u0022nested\\u0022:\\u0022System.String:value\\u0022}\"}";

		// Act
		var result = DataTypeSerializer.Deserialize(value);

		// Assert
		Assert.IsInstanceOfType(result, typeof(ApplicationDataCompositeValue));
		var compositeValue = (ApplicationDataCompositeValue)result;
		Assert.IsInstanceOfType(compositeValue["key"], typeof(ApplicationDataCompositeValue));
		var nestedCompositeValue = (ApplicationDataCompositeValue)compositeValue["key"];
		Assert.AreEqual("value", nestedCompositeValue["nested"]);
	}
}
