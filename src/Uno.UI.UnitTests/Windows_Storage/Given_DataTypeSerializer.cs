using System;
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
