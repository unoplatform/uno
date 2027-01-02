#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Windows.Foundation.Collections;
using Windows.Storage;

namespace Uno.UI.Samples.Tests.Windows_Storage;

[TestClass]
public class Given_ApplicationDataContainer
{
	[TestCleanup]
	public void Cleanup() => ClearAllSettings();

	[TestInitialize]
	public void Initialize() => ClearAllSettings();

	private void ClearAllSettings()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		SUT.Values.Clear();
		foreach (var container in SUT.Containers.ToList())
		{
			SUT.DeleteContainer(container.Key);
		}
	}

	[TestMethod]
	public void When_Nothing()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		Assert.IsNotNull(SUT.Values);
		Assert.HasCount(0, SUT.Values);
		Assert.HasCount(0, SUT.Containers);
	}

	[TestMethod]
	public void When_SetString()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		SUT.Values["test"] = "42";

		Assert.AreEqual("42", SUT.Values["test"]);
	}

	[TestMethod]
	public void When_AllValues()
	{
		var values = new object[] {
			(bool)false,
			(bool)true,

			(byte)0,
			(byte)0xFF,
			(byte)0x7F,

			// (char)0, // Not supported yet
			(char)0xFF,

			DateTimeOffset.FromUnixTimeSeconds(0),
			DateTimeOffset.FromUnixTimeSeconds(0xFFFFF),

			(double)0,
			(double)42.0,
			//(double)double.NaN, // Not supported yet
			//(double)double.MaxValue, // Not supported yet
			//(double)double.MinValue, // Not supported yet

			Guid.Parse("{52460AC2-5AFA-4677-A0C2-52B6B5729006}"),

			(short)0,
			(short)0x7FFF,

			(int)0,
			(int)int.MinValue,
			(int)int.MaxValue,

			(long)0,
			(long)long.MinValue,
			(long)long.MaxValue,

			(float)0.0,
			(float)42.0,

			(string)"test",

			(byte)0,
			(byte)0x0FF,

			(ushort)0x0,
			(ushort)0xFFFF,

			(uint)0x0,
			(uint)uint.MaxValue,
			(uint)uint.MinValue,

			(ulong)0x0,
			(ulong)ulong.MaxValue,
			(ulong)ulong.MinValue,

			new Windows.Foundation.Size(0, 0),
			Windows.Foundation.Size.Empty,
			new Windows.Foundation.Size(42, 43),

			TimeSpan.FromSeconds(42),
			TimeSpan.Zero,

			new Windows.Foundation.Point(0, 0),
			new Windows.Foundation.Point(43, 42),

			new Windows.Foundation.Rect(0, 0, 0, 0),
			new Windows.Foundation.Rect(1, 2, 3, 4),
			Windows.Foundation.Rect.Empty,

			// new Uri("http://www.microsoft.com"), // Not supported yet
		};

		var SUT = ApplicationData.Current.LocalSettings;

		for (int i = 0; i < values.Length; i++)
		{
			var propertyName = $"Prop{i}";
			SUT.Values[propertyName] = values[i];

			Assert.AreEqual(values[i], SUT.Values[propertyName]);
		}
	}

	[TestMethod]
	[DataRow("en-US")]
	[DataRow("de-DE")]
	public void When_Foundation_Values_Then_Culture_Is_Ignored(string culture)
	{
		var values = new object[]
		{
			new Windows.Foundation.Point(1.5, -2.25),
			new Windows.Foundation.Size(1.5, 2.25),
			Windows.Foundation.Size.Empty,
			new Windows.Foundation.Rect(1.5, -2.25, 3.5, 4.75),
			Windows.Foundation.Rect.Empty,
		};

		var SUT = ApplicationData.Current.LocalSettings;
		var previousCulture = CultureInfo.CurrentCulture;

		try
		{
			for (int i = 0; i < values.Length; i++)
			{
				CultureInfo.CurrentCulture = new CultureInfo(culture);
				SUT.Values[$"Prop{i}"] = values[i];

				CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
				Assert.AreEqual(values[i], SUT.Values[$"Prop{i}"]);
			}
		}
		finally
		{
			CultureInfo.CurrentCulture = previousCulture;
		}
	}

	[TestMethod]
	public void When_UpdateString()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		SUT.Values["test"] = "42";
		Assert.AreEqual("42", SUT.Values["test"]);

		SUT.Values["test"] = "43";
		Assert.AreEqual("43", SUT.Values["test"]);
	}

	[TestMethod]
	public void When_Remove()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		SUT.Values["test"] = "42";
		Assert.AreEqual("42", SUT.Values["test"]);

		SUT.Values.Remove("test");
		Assert.IsFalse(SUT.Values.ContainsKey("test"));
	}

	[TestMethod]
	public void When_TryGetValue()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		SUT.Values.Add("test", "42");
		Assert.AreEqual("42", SUT.Values["test"]);

		var result = SUT.Values.TryGetValue("test", out var value);
		Assert.IsTrue(result);
		Assert.AreEqual("42", value);

		var result2 = SUT.Values.TryGetValue("test2", out var value2);
		Assert.IsFalse(result2);
		Assert.IsNull(value2);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UIKit)]
	public void When_Cleared_Then_Only_Own_Keys_Are_Visible()
	{
		// On Apple platforms the settings live in their own NSUserDefaults suite. Enumeration must
		// report that suite alone - not the keys the OS and Apple frameworks keep in the standard
		// and global domains, which a merged dictionaryRepresentation would also return.
		var SUT = ApplicationData.Current.LocalSettings;

		SUT.Values.Clear();
		Assert.IsEmpty(SUT.Values);
		Assert.AreEqual(0, SUT.Values.Count);

		SUT.Values["only_key"] = "1";

		Assert.AreEqual(1, SUT.Values.Count);
		Assert.AreEqual("only_key", SUT.Values.Keys.Single());
	}

	[TestMethod]
	public void When_GetAllKeys()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var originalCount = SUT.Values.Count;

		Assert.DoesNotContain("test", SUT.Values.Keys);
		Assert.DoesNotContain("test2", SUT.Values.Keys);
		Assert.DoesNotContain("42", SUT.Values.Values);
		Assert.DoesNotContain("43", SUT.Values.Values);

		SUT.Values.Add("test", "42");
		SUT.Values.Add("test2", "43");

		Assert.HasCount(originalCount + 2, SUT.Values);
		Assert.HasCount(originalCount + 2, SUT.Values.Keys);
		Assert.Contains("test", SUT.Values.Keys);
		Assert.Contains("test2", SUT.Values.Keys);

		Assert.HasCount(originalCount + 2, SUT.Values.Values);
		Assert.Contains("42", SUT.Values.Values);
		Assert.Contains("43", SUT.Values.Values);
	}

	[TestMethod]
	public void When_EnumerateOverValues()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		SUT.Values.Add("enumerate_over_values_one", "11");
		SUT.Values.Add("enumerate_over_values_two", "22");
		SUT.Values.Add("enumerate_over_values_three", "33");

		List<string> keysPresent = SUT.Values.Keys.ToList();

		foreach (var value in SUT.Values)
		{
			keysPresent.Remove(value.Key);
		}

		Assert.IsEmpty(keysPresent);
	}

	[TestMethod]
	public void When_NullValueSetViaIndexer()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var key = "test";
		SUT.Values[key] = null!;
		Assert.IsFalse(SUT.Values.ContainsKey(key));
	}

	[TestMethod]
	public void When_NullValueAdded()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var key = "test";
		SUT.Values.Add(key, null!);
		Assert.IsFalse(SUT.Values.ContainsKey(key));
	}

	[TestMethod]
	public void When_AddIsCalledWithKeyValuePair()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var key = "test";
		var value = "something";
		SUT.Values.Add(new KeyValuePair<string, object>(key, value));
		Assert.AreEqual(value, SUT.Values[key]);
	}

	[TestMethod]
	public void When_AddIsCalledRepeatedly()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var key = "test";
		var value = "something";
		var secondValue = "somethingElse";
		SUT.Values.Add(key, value);
		Assert.ThrowsExactly<ArgumentException>(
			() => SUT.Values.Add(key, secondValue));
	}

	[TestMethod]
	public void When_IndexerClearsSettingWithNull()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var key = "test";
		var value = "something";
		SUT.Values.Add(key, value);
		SUT.Values[key] = null!;
		Assert.IsFalse(SUT.Values.ContainsKey(key));
	}

	[TestMethod]
	public void When_AddNullTriesToClearSetting()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var key = "test";
		var value = "something";
		SUT.Values.Add(key, value);
		Assert.ThrowsExactly<ArgumentException>(
			() => SUT.Values.Add(key, null!));
	}

	[TestMethod]
	public void When_KeyDoesNotExist()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		Assert.IsNull(SUT.Values["ThisKeyDoesNotExist"]);
	}

	[TestMethod]
	public void When_Container_Values_Type()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		Assert.IsInstanceOfType(SUT.Values, typeof(ApplicationDataContainerSettings));
	}

	[TestMethod]
	public void When_KeyDoesNotExist_TryGetValue()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		Assert.IsFalse(SUT.Values.TryGetValue("ThisKeyDoesNotExist", out var value));
		Assert.IsNull(value);
	}

	[TestMethod]
	public void When_KeyDoesNotExist_Remove()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		Assert.IsFalse(SUT.Values.Remove("ThisKeyDoesNotExist"));
	}

	[TestMethod]
	public void When_KeyDoesNotExist_ContainsKey()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		Assert.IsFalse(SUT.Values.ContainsKey("ThisKeyDoesNotExist"));
	}

	[TestMethod]
	public void When_Store_Composite()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		var composite = new ApplicationDataCompositeValue();
		composite["key1"] = "value1";
		composite["key2"] = "value2";

		SUT.Values["composite"] = composite;

		var result = SUT.Values["composite"] as ApplicationDataCompositeValue;

		Assert.IsNotNull(result);
		Assert.IsTrue(result.ContainsKey("key1"));
		Assert.IsFalse(result.ContainsKey("key3"));
	}

	[TestMethod]
	public void When_Change_Key_In_Composite_Instance()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		var composite = new ApplicationDataCompositeValue();
		composite["key1"] = "value1";
		composite["key2"] = "value2";

		SUT.Values["composite"] = composite;

		var result = SUT.Values["composite"] as ApplicationDataCompositeValue;

		Assert.IsNotNull(result);
		Assert.IsTrue(result.ContainsKey("key1"));
		Assert.IsFalse(result.ContainsKey("key3"));

		result["key1"] = "value3";

		result = SUT.Values["composite"] as ApplicationDataCompositeValue;
		Assert.IsNotNull(result);

		Assert.AreEqual("value1", result["key1"]);
	}

	[TestMethod]
	public void When_Remove_Key_From_Composite_Instance()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		var composite = new ApplicationDataCompositeValue();
		composite["key1"] = "value1";
		composite["key2"] = "value2";

		SUT.Values["composite"] = composite;

		var result = SUT.Values["composite"] as ApplicationDataCompositeValue;

		Assert.IsNotNull(result);
		Assert.IsTrue(result.ContainsKey("key1"));
		Assert.IsFalse(result.ContainsKey("key3"));

		result.Remove("key1");

		result = SUT.Values["composite"] as ApplicationDataCompositeValue;
		Assert.IsNotNull(result);

		Assert.IsTrue(result.ContainsKey("key1"));
	}

	[TestMethod]
	public void When_Clear_Composite_Instance()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		var composite = new ApplicationDataCompositeValue();
		composite["key1"] = "value1";
		composite["key2"] = "value2";

		SUT.Values["composite"] = composite;

		var result = SUT.Values["composite"] as ApplicationDataCompositeValue;

		Assert.IsNotNull(result);
		Assert.IsTrue(result.ContainsKey("key1"));
		Assert.IsFalse(result.ContainsKey("key3"));

		result.Clear();

		result = SUT.Values["composite"] as ApplicationDataCompositeValue;
		Assert.IsNotNull(result);

		Assert.HasCount(2, result);
	}

	[TestMethod]
	public void When_Composite_Changed_Overwrite()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		var composite = new ApplicationDataCompositeValue();
		composite["key1"] = "value1";
		composite["key2"] = "value2";

		SUT.Values["composite"] = composite;

		var result = SUT.Values["composite"] as ApplicationDataCompositeValue;

		Assert.IsNotNull(result);
		Assert.IsTrue(result.ContainsKey("key1"));
		Assert.IsFalse(result.ContainsKey("key3"));

		result["key1"] = "value3";
		result["key3"] = "value4";

		SUT.Values["composite"] = result;

		result = SUT.Values["composite"] as ApplicationDataCompositeValue;
		Assert.IsNotNull(result);

		Assert.HasCount(3, result);
		Assert.AreEqual("value3", result["key1"]);
		Assert.AreEqual("value2", result["key2"]);
		Assert.AreEqual("value4", result["key3"]);
	}

	[TestMethod]
	public void When_Nested_Container_Create()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var container = SUT.CreateContainer("nested", ApplicationDataCreateDisposition.Always);
		Assert.IsNotNull(container);
		Assert.AreEqual("nested", container.Name);
		Assert.HasCount(1, SUT.Containers);
	}

	[TestMethod]
	public void When_Nested_Container_Create_Existing_Always()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var container = SUT.CreateContainer("nested", ApplicationDataCreateDisposition.Always);
		container.Values["test"] = "42";
		Assert.IsNotNull(container);
		Assert.AreEqual("nested", container.Name);
		Assert.HasCount(1, SUT.Containers);
		var container2 = SUT.CreateContainer("nested", ApplicationDataCreateDisposition.Always);
		Assert.IsNotNull(container2);
		Assert.AreEqual("nested", container2.Name);
		Assert.HasCount(1, SUT.Containers);
		Assert.AreEqual("42", container2.Values["test"]);
	}

	[TestMethod]
	public void When_Nested_Container_Create_Existing_NotFound()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var act = () => SUT.CreateContainer("nonexistent", ApplicationDataCreateDisposition.Existing);
		act.Should().Throw<Exception>();
		Assert.HasCount(0, SUT.Containers);
	}

	[TestMethod]
	public void When_Nested_Container_Create_Existing_Found()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var container = SUT.CreateContainer("nested", ApplicationDataCreateDisposition.Always);
		container.Values["test"] = "42";
		Assert.IsNotNull(container);
		Assert.AreEqual("nested", container.Name);
		Assert.HasCount(1, SUT.Containers);

		var container2 = SUT.CreateContainer("nested", ApplicationDataCreateDisposition.Existing);
		Assert.IsNotNull(container2);
		Assert.AreEqual("nested", container2.Name);
		Assert.HasCount(1, SUT.Containers);
		Assert.AreEqual("42", container2.Values["test"]);
	}

	[TestMethod]
	public void When_Nested_Container_Create_Existing_Nested_NotFound()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var container = SUT.CreateContainer("nested", ApplicationDataCreateDisposition.Always);
		Assert.IsNotNull(container);

		var act = () => container.CreateContainer("nonexistent", ApplicationDataCreateDisposition.Existing);
		act.Should().Throw<Exception>();
		Assert.HasCount(0, container.Containers);
	}

	[TestMethod]
	public void When_Nested_Container_Create_Existing_Nested_Found()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var container = SUT.CreateContainer("nested", ApplicationDataCreateDisposition.Always);
		var innerContainer = container.CreateContainer("inner", ApplicationDataCreateDisposition.Always);
		innerContainer.Values["innerValue"] = "123";

		var foundContainer = container.CreateContainer("inner", ApplicationDataCreateDisposition.Existing);
		Assert.IsNotNull(foundContainer);
		Assert.AreEqual("inner", foundContainer.Name);
		Assert.AreEqual("123", foundContainer.Values["innerValue"]);
	}

	[TestMethod]
	public void When_Multiple_Nesting_Containers_Structure()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var container = SUT.CreateContainer("nested", ApplicationDataCreateDisposition.Always);
		Assert.IsNotNull(container);
		Assert.AreEqual("nested", container.Name);
		Assert.HasCount(1, SUT.Containers);
		var container2 = container.CreateContainer("nested2", ApplicationDataCreateDisposition.Always);
		Assert.IsNotNull(container2);
		Assert.AreEqual("nested2", container2.Name);
		Assert.HasCount(1, container.Containers);

		var container3 = container.CreateContainer("nested3", ApplicationDataCreateDisposition.Always);
		Assert.IsNotNull(container3);
		Assert.AreEqual("nested3", container3.Name);
		Assert.HasCount(2, container.Containers);

		Assert.HasCount(1, SUT.Containers);

		var containerRoot2 = SUT.CreateContainer("nestedRoot2", ApplicationDataCreateDisposition.Always);
		Assert.IsNotNull(containerRoot2);
		Assert.AreEqual("nestedRoot2", containerRoot2.Name);
		Assert.HasCount(2, SUT.Containers);
	}

	[TestMethod]
	public void When_Nested_Container_Delete()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var container = SUT.CreateContainer("nested", ApplicationDataCreateDisposition.Always);
		Assert.IsNotNull(container);
		Assert.AreEqual("nested", container.Name);
		Assert.HasCount(1, SUT.Containers);
		SUT.DeleteContainer("nested");
		Assert.HasCount(0, SUT.Containers);
	}

	[TestMethod]
	public void When_Nested_Container_Value_Not_In_Root()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var container = SUT.CreateContainer("nested", ApplicationDataCreateDisposition.Always);
		Assert.IsNotNull(container);
		Assert.AreEqual("nested", container.Name);
		Assert.HasCount(1, SUT.Containers);
		container.Values["test"] = "42";
		Assert.AreEqual("42", container.Values["test"]);
		Assert.IsFalse(SUT.Values.ContainsKey("test"));

		SUT.Values["test"] = "43";
		Assert.AreEqual("43", SUT.Values["test"]);
		Assert.AreEqual("42", container.Values["test"]);
	}

	[TestMethod]
	public void When_Nested_Container_Not_Included_In_Values()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var container = SUT.CreateContainer("nested", ApplicationDataCreateDisposition.Always);
		Assert.IsNotNull(container);
		Assert.AreEqual("nested", container.Name);
		Assert.HasCount(1, SUT.Containers);
		container.Values["test"] = "42";
		Assert.HasCount(1, SUT.Containers);
		Assert.HasCount(0, SUT.Values);
	}

	// Note: WinUI does not raise MapChanged events for ApplicationDataContainerSettings,
	// but Uno Platform does for consistency with other IObservableMap implementations.

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void When_MapChanged_Indexer_Insert()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var settings = (IObservableMap<string, object>)SUT.Values;

		CollectionChange? lastChange = null;
		string? lastKey = null;
		int eventCount = 0;

		settings.MapChanged += (sender, args) =>
		{
			lastChange = args.CollectionChange;
			lastKey = args.Key;
			eventCount++;
		};

		SUT.Values["mapchanged_insert_test"] = "value";

		Assert.AreEqual(1, eventCount);
		Assert.AreEqual(CollectionChange.ItemInserted, lastChange);
		Assert.AreEqual("mapchanged_insert_test", lastKey);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void When_MapChanged_Indexer_Update()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var settings = (IObservableMap<string, object>)SUT.Values;

		SUT.Values["mapchanged_update_test"] = "value1";

		CollectionChange? lastChange = null;
		string? lastKey = null;
		int eventCount = 0;

		settings.MapChanged += (sender, args) =>
		{
			lastChange = args.CollectionChange;
			lastKey = args.Key;
			eventCount++;
		};

		SUT.Values["mapchanged_update_test"] = "value2";

		Assert.AreEqual(1, eventCount);
		Assert.AreEqual(CollectionChange.ItemChanged, lastChange);
		Assert.AreEqual("mapchanged_update_test", lastKey);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void When_MapChanged_Add()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var settings = (IObservableMap<string, object>)SUT.Values;

		CollectionChange? lastChange = null;
		string? lastKey = null;
		int eventCount = 0;

		settings.MapChanged += (sender, args) =>
		{
			lastChange = args.CollectionChange;
			lastKey = args.Key;
			eventCount++;
		};

		SUT.Values.Add("mapchanged_add_test", "value");

		Assert.AreEqual(1, eventCount);
		Assert.AreEqual(CollectionChange.ItemInserted, lastChange);
		Assert.AreEqual("mapchanged_add_test", lastKey);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void When_MapChanged_Remove()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var settings = (IObservableMap<string, object>)SUT.Values;

		SUT.Values["mapchanged_remove_test"] = "value";

		CollectionChange? lastChange = null;
		string? lastKey = null;
		int eventCount = 0;

		settings.MapChanged += (sender, args) =>
		{
			lastChange = args.CollectionChange;
			lastKey = args.Key;
			eventCount++;
		};

		SUT.Values.Remove("mapchanged_remove_test");

		Assert.AreEqual(1, eventCount);
		Assert.AreEqual(CollectionChange.ItemRemoved, lastChange);
		Assert.AreEqual("mapchanged_remove_test", lastKey);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void When_MapChanged_Remove_NonExistent()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var settings = (IObservableMap<string, object>)SUT.Values;

		int eventCount = 0;

		settings.MapChanged += (sender, args) =>
		{
			eventCount++;
		};

		SUT.Values.Remove("mapchanged_nonexistent_key");

		Assert.AreEqual(0, eventCount);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void When_MapChanged_Clear()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var settings = (IObservableMap<string, object>)SUT.Values;

		SUT.Values["mapchanged_clear_test1"] = "value1";
		SUT.Values["mapchanged_clear_test2"] = "value2";

		CollectionChange? lastChange = null;
		string? lastKey = null;
		int eventCount = 0;

		settings.MapChanged += (sender, args) =>
		{
			lastChange = args.CollectionChange;
			lastKey = args.Key;
			eventCount++;
		};

		SUT.Values.Clear();

		Assert.AreEqual(1, eventCount);
		Assert.AreEqual(CollectionChange.Reset, lastChange);
		Assert.IsNull(lastKey);
	}

	[TestMethod]
	public void When_Nested_Container_Keys_Are_Relative()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var container = SUT.CreateContainer("keysRelative", ApplicationDataCreateDisposition.Always);
		container.Values["alpha"] = "1";
		container.Values["beta"] = "2";

		var keys = container.Values.Keys.ToList();
		Assert.Contains("alpha", keys);
		Assert.Contains("beta", keys);
		// Keys should not contain the container path prefix
		Assert.IsFalse(keys.Any(k => k.Contains("keysRelative")));
	}

	[TestMethod]
	public void When_Nested_Container_Enumerate()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var container = SUT.CreateContainer("enumerate", ApplicationDataCreateDisposition.Always);
		container.Values["x"] = "10";
		container.Values["y"] = "20";

		var dict = new Dictionary<string, object>();
		foreach (var kvp in container.Values)
		{
			dict[kvp.Key] = kvp.Value;
		}

		Assert.AreEqual("10", dict["x"]);
		Assert.AreEqual("20", dict["y"]);
		Assert.IsFalse(dict.Keys.Any(k => k.Contains("enumerate")));
	}

	[TestMethod]
	public void When_Delete_Container_Does_Not_Corrupt_Sibling()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var containerA = SUT.CreateContainer("siblingA", ApplicationDataCreateDisposition.Always);
		var containerB = SUT.CreateContainer("siblingB", ApplicationDataCreateDisposition.Always);

		containerA.Values["a1"] = "value_a1";
		containerB.Values["b1"] = "value_b1";

		// Delete container A
		SUT.DeleteContainer("siblingA");

		// Container B should still be intact
		Assert.HasCount(1, SUT.Containers);
		Assert.AreEqual("value_b1", containerB.Values["b1"]);
		Assert.IsTrue(SUT.Containers.ContainsKey("siblingB"));
	}

	[TestMethod]
	public void When_Delete_Container_Does_Not_Corrupt_Root_Settings()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		SUT.Values["rootSetting"] = "rootValue";
		var container = SUT.CreateContainer("toDelete", ApplicationDataCreateDisposition.Always);
		container.Values["nested"] = "nestedValue";

		SUT.DeleteContainer("toDelete");

		// Root settings should still be intact
		Assert.AreEqual("rootValue", SUT.Values["rootSetting"]);
		Assert.HasCount(0, SUT.Containers);
	}

	[TestMethod]
	public void When_CopyTo()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		SUT.Values["one"] = "1";
		SUT.Values["two"] = "2";

		var exactFit = new KeyValuePair<string, object>[2];
		SUT.Values.CopyTo(exactFit, 0);
		CollectionAssert.AreEquivalent(new[] { "one", "two" }, exactFit.Select(p => p.Key).ToArray());

		var offset = new KeyValuePair<string, object>[3];
		SUT.Values.CopyTo(offset, 1);
		Assert.AreEqual(default, offset[0]);
		CollectionAssert.AreEquivalent(new[] { "one", "two" }, offset.Skip(1).Select(p => p.Key).ToArray());

		Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => SUT.Values.CopyTo(new KeyValuePair<string, object>[2], -1));
		Assert.ThrowsExactly<ArgumentException>(() => SUT.Values.CopyTo(new KeyValuePair<string, object>[2], 1));
	}

	[TestMethod]
	public void When_CopyTo_Empty_At_End_Of_Array()
	{
		// An empty set fits at the very end of an array: arrayIndex == array.Length is not out of range.
		var SUT = ApplicationData.Current.LocalSettings;
		var array = new KeyValuePair<string, object>[2];

		SUT.Values.CopyTo(array, array.Length);
	}

	[TestMethod]
	public void When_Key_Starts_With_Underscores()
	{
		// No key is reserved: a container holds nothing but the application's own settings.
		var SUT = ApplicationData.Current.LocalSettings;

		SUT.Values["__legacy"] = "value";

		Assert.IsTrue(SUT.Values.ContainsKey("__legacy"));
		Assert.AreEqual("value", SUT.Values["__legacy"]);
		Assert.Contains("__legacy", SUT.Values.Keys);
		Assert.Contains("value", SUT.Values.Values);
		Assert.HasCount(1, SUT.Values);
		Assert.Contains(new KeyValuePair<string, object>("__legacy", "value"), SUT.Values.ToList());

		SUT.Values.Clear();

		Assert.IsFalse(SUT.Values.ContainsKey("__legacy"));
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void When_MapChanged_Indexer_Null_Removes()
	{
		// Assigning null removes the setting, so the reported change must be the removal.
		var SUT = ApplicationData.Current.LocalSettings;
		SUT.Values["test"] = "42";

		var changes = new List<(CollectionChange Change, string Key)>();
		void OnMapChanged(IObservableMap<string, object> sender, IMapChangedEventArgs<string> args)
			=> changes.Add((args.CollectionChange, args.Key));

		((IObservableMap<string, object>)SUT.Values).MapChanged += OnMapChanged;
		try
		{
			SUT.Values["test"] = null!;
		}
		finally
		{
			((IObservableMap<string, object>)SUT.Values).MapChanged -= OnMapChanged;
		}

		Assert.IsFalse(SUT.Values.ContainsKey("test"));
		Assert.HasCount(1, changes);
		Assert.AreEqual(CollectionChange.ItemRemoved, changes[0].Change);
		Assert.AreEqual("test", changes[0].Key);
	}

	[TestMethod]
	public void When_Clear_Values_Does_Not_Delete_Containers()
	{
		// Clear() removes the settings of this container only. Containers are a separate namespace,
		// removed through DeleteContainer.
		var SUT = ApplicationData.Current.LocalSettings;
		SUT.Values["rootSetting"] = "rootValue";
		var container = SUT.CreateContainer("survivor", ApplicationDataCreateDisposition.Always);
		container.Values["nested"] = "nestedValue";

		SUT.Values.Clear();

		Assert.HasCount(0, SUT.Values);
		Assert.IsTrue(SUT.Containers.ContainsKey("survivor"));
		Assert.AreEqual("nestedValue", SUT.Containers["survivor"].Values["nested"]);
	}

	[TestMethod]
	public void When_Nested_Container_Keys_Are_Hidden_From_Parent()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		SUT.Values["rootSetting"] = "rootValue";

		var container = SUT.CreateContainer("child", ApplicationDataCreateDisposition.Always);
		container.Values["nested"] = "nestedValue";

		// The child's settings must not leak into the parent's.
		Assert.HasCount(1, SUT.Values);
		Assert.Contains("rootSetting", SUT.Values.Keys);
		Assert.AreEqual(1, SUT.Values.Keys.Count);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void When_Container_Name_Is_Null_Or_Empty()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		Assert.ThrowsExactly<ArgumentNullException>(() => SUT.CreateContainer(null!, ApplicationDataCreateDisposition.Always));
		Assert.ThrowsExactly<ArgumentException>(() => SUT.CreateContainer("", ApplicationDataCreateDisposition.Always));
		Assert.ThrowsExactly<ArgumentNullException>(() => SUT.DeleteContainer(null!));
		Assert.ThrowsExactly<ArgumentException>(() => SUT.DeleteContainer(""));
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void When_Setting_Key_Is_Null()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		Assert.ThrowsExactly<ArgumentNullException>(() => SUT.Values[null!] = "value");
		Assert.ThrowsExactly<ArgumentNullException>(() => _ = SUT.Values[null!]);
		Assert.ThrowsExactly<ArgumentNullException>(() => SUT.Values.ContainsKey(null!));
		Assert.ThrowsExactly<ArgumentNullException>(() => SUT.Values.Remove(null!));
	}

	[TestMethod]
	public void When_Delete_Container_That_Does_Not_Exist()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		SUT.Values["rootSetting"] = "rootValue";

		SUT.DeleteContainer("neverCreated");

		Assert.HasCount(0, SUT.Containers);
		Assert.AreEqual("rootValue", SUT.Values["rootSetting"]);
	}

	[TestMethod]
	public void When_Container_Recreated_After_Delete()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var container = SUT.CreateContainer("recreated", ApplicationDataCreateDisposition.Always);
		container.Values["stale"] = "value";
		container.CreateContainer("child", ApplicationDataCreateDisposition.Always).Values["stale"] = "value";

		SUT.DeleteContainer("recreated");
		var recreated = SUT.CreateContainer("recreated", ApplicationDataCreateDisposition.Always);

		Assert.HasCount(0, recreated.Values);
		Assert.HasCount(0, recreated.Containers);
		Assert.HasCount(0, recreated.CreateContainer("child", ApplicationDataCreateDisposition.Always).Values);
	}

	[TestMethod]
	public void When_Container_And_Setting_Share_A_Name()
	{
		// Containers and settings are separate namespaces.
		var SUT = ApplicationData.Current.LocalSettings;
		SUT.Values["shared"] = "setting";
		var container = SUT.CreateContainer("shared", ApplicationDataCreateDisposition.Always);
		container.Values["shared"] = "nested";

		Assert.AreEqual("setting", SUT.Values["shared"]);
		Assert.AreEqual("nested", container.Values["shared"]);

		SUT.DeleteContainer("shared");

		Assert.AreEqual("setting", SUT.Values["shared"]);
	}

	[TestMethod]
	public void When_Container_Opened_Twice()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var first = SUT.CreateContainer("twice", ApplicationDataCreateDisposition.Always);
		var second = SUT.CreateContainer("twice", ApplicationDataCreateDisposition.Existing);

		first.Values["key"] = "value";

		Assert.AreEqual("value", second.Values["key"]);
		Assert.AreEqual("value", SUT.Containers["twice"].Values["key"]);
	}

	[TestMethod]
	public void When_Container_Name_Has_Unusual_Characters()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		string[] names = ["with space", "with/slash", "with:colon", "ünïcödé 😀", "%41", "a.b", new string('x', 255)];

		foreach (var name in names)
		{
			SUT.CreateContainer(name, ApplicationDataCreateDisposition.Always).Values["name"] = name;
		}

		Assert.HasCount(names.Length, SUT.Containers);

		foreach (var name in names)
		{
			Assert.AreEqual(name, SUT.Containers[name].Name);
			Assert.AreEqual(name, SUT.Containers[name].Values["name"]);
		}
	}

	[TestMethod]
	public void When_Setting_Key_Has_Unusual_Characters()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		string[] keys = [" ", "with space", "with:colon", "with/slash", "\uE000private-use", "ünïcödé 😀", "line\nbreak", new string('k', 200)];

		foreach (var key in keys)
		{
			SUT.Values[key] = key;
		}

		Assert.HasCount(keys.Length, SUT.Values);
		CollectionAssert.AreEquivalent(keys, SUT.Values.Keys.ToArray());

		foreach (var key in keys)
		{
			Assert.AreEqual(key, SUT.Values[key]);
		}
	}

	// Windows reads the backslash as a container path and stores the value in a container named "with".
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void When_Setting_Key_Has_Backslash()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		SUT.Values["with\\backslash"] = "value";

		Assert.AreEqual("value", SUT.Values["with\\backslash"]);
		CollectionAssert.AreEqual(new[] { "with\\backslash" }, SUT.Values.Keys.ToArray());
		Assert.HasCount(0, SUT.Containers);
	}

	[TestMethod]
	public void When_Deeply_Nested_Containers()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var container = SUT;

		for (var depth = 0; depth < 16; depth++)
		{
			container = container.CreateContainer(new string('n', 64), ApplicationDataCreateDisposition.Always);
			container.Values["depth"] = depth;
		}

		container = SUT;

		for (var depth = 0; depth < 16; depth++)
		{
			container = container.Containers.Values.Single();
			Assert.AreEqual(depth, container.Values["depth"]);
		}

		SUT.DeleteContainer(new string('n', 64));

		Assert.HasCount(0, SUT.Containers);
	}

	[TestMethod]
	public void When_Many_Settings_And_Containers()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		for (var i = 0; i < 20; i++)
		{
			var container = SUT.CreateContainer("container" + i, ApplicationDataCreateDisposition.Always);

			for (var j = 0; j < 25; j++)
			{
				container.Values["key" + j] = i * 1000 + j;
			}
		}

		Assert.HasCount(20, SUT.Containers);
		Assert.HasCount(0, SUT.Values);

		foreach (var (name, container) in SUT.Containers)
		{
			var i = int.Parse(name.Substring("container".Length));

			Assert.HasCount(25, container.Values);
			Assert.AreEqual(i * 1000 + 24, container.Values["key24"]);
		}
	}

#if HAS_UNO
	[TestMethod]
	public void When_Setting_Key_Is_Empty_Or_Long()
	{
		// Windows stores a setting as a registry value, whose name is limited to 255 characters.
		var SUT = ApplicationData.Current.LocalSettings;
		var longKey = new string('k', 4096);

		SUT.Values[""] = "empty";
		SUT.Values[longKey] = "long";

		Assert.AreEqual("empty", SUT.Values[""]);
		Assert.AreEqual("long", SUT.Values[longKey]);
		Assert.HasCount(2, SUT.Values);
	}

	[TestMethod]
	public void When_Container_Name_Is_Not_Valid()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		Assert.ThrowsExactly<ArgumentException>(() => SUT.CreateContainer("with\\backslash", ApplicationDataCreateDisposition.Always));
		Assert.ThrowsExactly<ArgumentException>(() => SUT.CreateContainer(new string('x', 256), ApplicationDataCreateDisposition.Always));
	}

	[TestMethod]
	public void When_Setting_Written_To_Deleted_Container()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var container = SUT.CreateContainer("deleted", ApplicationDataCreateDisposition.Always);
		container.Values["key"] = "value";

		SUT.DeleteContainer("deleted");

		Assert.ThrowsExactly<InvalidOperationException>(() => container.Values["key"] = "value");
		Assert.ThrowsExactly<InvalidOperationException>(() => _ = container.Values["key"]);
		Assert.ThrowsExactly<InvalidOperationException>(() => _ = container.Values.Count);
		Assert.ThrowsExactly<InvalidOperationException>(() => container.CreateContainer("child", ApplicationDataCreateDisposition.Always));
	}
#endif

	[TestMethod]
	public void When_Container_Deleted_Then_Its_Objects_Stay_Invalid()
	{
		var SUT = ApplicationData.Current.LocalSettings;
		var container = SUT.CreateContainer("deleted", ApplicationDataCreateDisposition.Always);
		var child = container.CreateContainer("child", ApplicationDataCreateDisposition.Always);

		SUT.DeleteContainer("deleted");
		var recreated = SUT.CreateContainer("deleted", ApplicationDataCreateDisposition.Always);

		// The objects of the deleted container do not come back to life with the new one.
		((Action)(() => container.Values["key"] = "value")).Should().Throw<Exception>();
		((Action)(() => child.Values["key"] = "value")).Should().Throw<Exception>();
		Assert.AreEqual("deleted", container.Name);
		Assert.HasCount(0, recreated.Values);
		Assert.HasCount(0, recreated.Containers);
	}

	[TestMethod]
	public void When_Container_Name_Is_Dot()
	{
		var SUT = ApplicationData.Current.LocalSettings;

		SUT.CreateContainer(".", ApplicationDataCreateDisposition.Always).Values["key"] = "dot";
		SUT.CreateContainer("..", ApplicationDataCreateDisposition.Always).Values["key"] = "dotdot";

		Assert.AreEqual("dot", SUT.Containers["."].Values["key"]);
		Assert.AreEqual("dotdot", SUT.Containers[".."].Values["key"]);
	}
}
