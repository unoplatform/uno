#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.Storage.Internal;
using Windows.Storage;

namespace Uno.UI.Tests.Windows_Storage;

// Each SettingsHierarchy over the same folder stands in for one process of the app, or for one launch of it.
[UITestClass]
public class Given_SettingsHierarchy
{
	private string _folder = null!;

	[TestInitialize]
	public void Initialize()
		=> _folder = Path.Combine(Path.GetTempPath(), "uno-settings-" + Guid.NewGuid().ToString("N"));

	[TestCleanup]
	public void Cleanup()
	{
		if (Directory.Exists(_folder))
		{
			Directory.Delete(_folder, recursive: true);
		}
	}

	[TestMethod]
	public void When_Relaunched_Then_Containers_And_Settings_Are_Kept()
	{
		var first = Launch();
		first.Values["root"] = 1;
		var child = first.CreateContainer("child", ApplicationDataCreateDisposition.Always);
		child.Values["nested"] = "value";
		child.CreateContainer("grandchild", ApplicationDataCreateDisposition.Always).Values["deep"] = true;

		var second = Launch();

		Assert.AreEqual(1, second.Values["root"]);
		Assert.AreEqual("value", second.Containers["child"].Values["nested"]);
		Assert.AreEqual(true, second.Containers["child"].Containers["grandchild"].Values["deep"]);
	}

	[TestMethod]
	public void When_Settings_Were_Written_By_A_Previous_Version_Then_They_Are_Read()
	{
		// Up to Uno Platform 7.1 the settings were this one file, holding the root container.
		SettingsFile legacyFile = new(Path.Combine(_folder, "Local.dat"));
		legacyFile.Set("Counter", "System.Int32:42");
		legacyFile.Set("Name", "System.String:Uno");

		var settings = Launch();

		Assert.AreEqual(42, settings.Values["Counter"]);
		Assert.AreEqual("Uno", settings.Values["Name"]);
		Assert.HasCount(2, settings.Values);
		Assert.HasCount(0, settings.Containers);
	}

	[TestMethod]
	public void When_Containers_Are_Used_Then_A_Previous_Version_Still_Reads_Its_Settings()
	{
		var settings = Launch();
		settings.Values["Counter"] = 42;
		settings.CreateContainer("child", ApplicationDataCreateDisposition.Always).Values["Counter"] = 1;

		// What a rolled back app, reading the one file it knows, finds.
		SettingsFile legacyFile = new(Path.Combine(_folder, "Local.dat"));

		Assert.AreEqual(1, legacyFile.Values.Count);
		Assert.AreEqual("System.Int32:42", legacyFile.Values["Counter"]);
	}

	[TestMethod]
	public void When_Two_Instances_Create_Different_Containers_Then_Both_Are_Kept()
	{
		var a = Launch();
		var b = Launch();

		// Both have read the list of containers before either adds to it.
		Assert.HasCount(0, a.Containers);
		Assert.HasCount(0, b.Containers);

		a.CreateContainer("fromA", ApplicationDataCreateDisposition.Always).Values["key"] = "a";
		b.CreateContainer("fromB", ApplicationDataCreateDisposition.Always).Values["key"] = "b";

		CollectionAssert.AreEquivalent(new[] { "fromA", "fromB" }, a.Containers.Keys.ToArray());
		CollectionAssert.AreEquivalent(new[] { "fromA", "fromB" }, b.Containers.Keys.ToArray());
		Assert.AreEqual("b", a.Containers["fromB"].Values["key"]);
		Assert.AreEqual("a", b.Containers["fromA"].Values["key"]);
	}

	[TestMethod]
	public void When_Another_Instance_Deletes_A_Container_Then_Writing_To_It_Fails()
	{
		var a = Launch();
		var b = Launch();
		var containerInA = a.CreateContainer("shared", ApplicationDataCreateDisposition.Always);
		containerInA.Values["key"] = "value";

		b.DeleteContainer("shared");

		Assert.HasCount(0, a.Containers);
		Assert.HasCount(0, containerInA.Values);
		Assert.ThrowsExactly<InvalidOperationException>(() => containerInA.Values["key"] = "value");
		Assert.ThrowsExactly<COMException>(() => a.CreateContainer("shared", ApplicationDataCreateDisposition.Existing));
	}

	[TestMethod]
	public void When_Delete_Is_Interrupted_Then_Container_Is_Gone_And_Leftovers_Are_Removed_Later()
	{
		FailingProvider provider = new(new SettingsFileStoreProvider(_folder, "Local"));
		ApplicationDataContainer settings = new(new SettingsHierarchy(provider), "", SettingsHierarchy.RootId, "Local", ApplicationDataLocality.Local);
		var container = settings.CreateContainer("parent", ApplicationDataCreateDisposition.Always);
		container.Values["key"] = "value";
		container.CreateContainer("child", ApplicationDataCreateDisposition.Always).Values["key"] = "value";
		settings.CreateContainer("other", ApplicationDataCreateDisposition.Always).Values["key"] = "kept";

		provider.FailAfterDeletes = 0;
		Assert.ThrowsExactly<IOException>(() => settings.DeleteContainer("parent"));

		// As after a crash: nothing of what the interrupted process held in memory is left.
		var relaunched = Launch();

		CollectionAssert.AreEquivalent(new[] { "other" }, relaunched.Containers.Keys.ToArray());

		var recreated = relaunched.CreateContainer("parent", ApplicationDataCreateDisposition.Always);

		Assert.HasCount(0, recreated.Values);
		Assert.HasCount(0, recreated.Containers);
		Assert.HasCount(0, recreated.CreateContainer("child", ApplicationDataCreateDisposition.Always).Values);

		// index.dat, the settings file of "other", and those the interrupted delete left of "parent" and "child".
		var containersFolder = Path.Combine(_folder, "Local.containers");
		Assert.AreEqual(4, Directory.GetFiles(containersFolder, "*.dat").Length);

		relaunched.DeleteContainer("parent");

		Assert.AreEqual(2, Directory.GetFiles(containersFolder, "*.dat").Length);
		Assert.AreEqual("kept", relaunched.Containers["other"].Values["key"]);
	}

	[TestMethod]
	public void When_Two_Instances_Create_The_Same_Container_Then_They_Share_It()
	{
		var a = Launch();
		var b = Launch();
		Assert.HasCount(0, a.Containers);
		Assert.HasCount(0, b.Containers);

		var fromA = a.CreateContainer("same", ApplicationDataCreateDisposition.Always);
		var fromB = b.CreateContainer("same", ApplicationDataCreateDisposition.Always);
		fromA.Values["a"] = 1;
		fromB.Values["b"] = 2;

		Assert.AreEqual(2, fromA.Values["b"]);
		Assert.AreEqual(1, fromB.Values["a"]);
		Assert.HasCount(1, Launch().Containers);
	}

	[TestMethod]
	public void When_Write_Races_A_Delete_Then_Recreated_Container_Does_Not_See_It()
	{
		var settings = Launch();
		var container = settings.CreateContainer("raced", ApplicationDataCreateDisposition.Always);
		container.Values["old"] = "value";

		// What a writer that passed its check just before the delete does: write to the store it had opened.
		var staleStore = container.Store;
		settings.DeleteContainer("raced");
		staleStore.Set("late", "System.String:late");

		var recreated = settings.CreateContainer("raced", ApplicationDataCreateDisposition.Always);

		Assert.HasCount(0, recreated.Values);
		Assert.HasCount(0, Launch().Containers["raced"].Values);
	}

	[TestMethod]
	public void When_Container_Is_Not_Used_Then_Its_Store_Is_Not_Opened()
	{
		CountingProvider provider = new(new SettingsFileStoreProvider(_folder, "Local"));
		ApplicationDataContainer settings = new(new SettingsHierarchy(provider), "", SettingsHierarchy.RootId, "Local", ApplicationDataLocality.Local);

		for (var i = 0; i < 10; i++)
		{
			settings.CreateContainer("container" + i, ApplicationDataCreateDisposition.Always);
		}

		Assert.HasCount(10, settings.Containers);
		Assert.AreEqual(0, provider.OpenedContainers);
		Assert.IsFalse(provider.RootOpened);

		settings.Containers["container3"].Values["key"] = "value";
		_ = settings.Containers["container3"].Values["key"];

		Assert.AreEqual(1, provider.OpenedContainers);
		Assert.IsFalse(provider.RootOpened);
	}

	[TestMethod]
	public void When_Version_Is_Set_Then_It_Is_Kept_Apart_From_The_Settings()
	{
		SettingsHierarchy hierarchy = new(new SettingsFileStoreProvider(_folder, "Local"));
		ApplicationDataContainer settings = new(hierarchy, "", SettingsHierarchy.RootId, "Local", ApplicationDataLocality.Local);

		Assert.AreEqual(0u, hierarchy.Version);

		hierarchy.Version = 7;

		Assert.AreEqual(7u, new SettingsHierarchy(new SettingsFileStoreProvider(_folder, "Local")).Version);
		Assert.HasCount(0, settings.Values);
		Assert.HasCount(0, settings.Containers);
	}

	[TestMethod]
	public void When_Stored_Value_Is_Not_Readable_Then_It_Reads_As_Null_And_Others_Are_Kept()
	{
		SettingsFile file = new(Path.Combine(_folder, "Local.dat"));
		file.Set("Good", "System.Int32:42");
		file.Set("Malformed", "System.Int32:not a number");
		file.Set("Foreign", "written by something else");
		file.Set("UnknownType", "System.Diagnostics.Process:1");

		var settings = Launch();

		Assert.AreEqual(42, settings.Values["Good"]);
		Assert.IsNull(settings.Values["Malformed"]);
		Assert.IsNull(settings.Values["Foreign"]);
		Assert.IsNull(settings.Values["UnknownType"]);
		Assert.HasCount(4, settings.Values);
		Assert.HasCount(4, settings.Values.ToList());

		// Reading must leave what could not be read where it is.
		Assert.AreEqual("written by something else", new SettingsFile(Path.Combine(_folder, "Local.dat")).Values["Foreign"]);
	}

	[TestMethod]
	public void When_Container_Can_Not_Be_Saved_Then_Create_Fails()
	{
		ApplicationDataContainer settings = new(new SettingsHierarchy(new FullIndexProvider()), "", SettingsHierarchy.RootId, "Local", ApplicationDataLocality.Local);

		Assert.ThrowsExactly<IOException>(() => settings.CreateContainer("child", ApplicationDataCreateDisposition.Always));
		Assert.HasCount(0, settings.Containers);
	}

	private ApplicationDataContainer Launch()
		=> new(new SettingsHierarchy(new SettingsFileStoreProvider(_folder, "Local")), "", SettingsHierarchy.RootId, "Local", ApplicationDataLocality.Local);

	// An index that is full: what it is asked to store is dropped, as local storage does over its quota.
	private sealed class FullIndexProvider : SettingsStoreProvider
	{
		internal override ISettingsStore OpenRoot() => new InMemorySettingsStore();

		internal override ISettingsStore OpenIndex() => new FullStore();

		internal override ISettingsStore OpenContainer(string id) => new InMemorySettingsStore();

		internal override void DeleteContainer(string id)
		{
		}

		private sealed class FullStore : ISettingsStore
		{
			public int Count => 0;

			public bool ContainsKey(string key) => false;

			public bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
			{
				value = null;
				return false;
			}

			public IReadOnlyCollection<string> GetKeys() => [];

			public IReadOnlyCollection<KeyValuePair<string, string>> GetEntries() => [];

			public void Set(string key, string value)
			{
			}

			public string GetOrAdd(string key, string value) => value;

			public bool Remove(string key) => false;

			public void Remove(IReadOnlyCollection<string> keys)
			{
			}

			public void Clear()
			{
			}
		}
	}

	private sealed class FailingProvider(SettingsStoreProvider inner) : SettingsStoreProvider
	{
		internal int? FailAfterDeletes { get; set; }

		internal override ISettingsStore OpenRoot() => inner.OpenRoot();

		internal override ISettingsStore OpenIndex() => inner.OpenIndex();

		internal override ISettingsStore OpenContainer(string id) => inner.OpenContainer(id);

		internal override void DeleteContainer(string id)
		{
			if (FailAfterDeletes-- == 0)
			{
				throw new IOException("Interrupted");
			}

			inner.DeleteContainer(id);
		}
	}

	private sealed class CountingProvider(SettingsStoreProvider inner) : SettingsStoreProvider
	{
		internal int OpenedContainers { get; private set; }

		internal bool RootOpened { get; private set; }

		internal override ISettingsStore OpenRoot()
		{
			RootOpened = true;
			return inner.OpenRoot();
		}

		internal override ISettingsStore OpenIndex() => inner.OpenIndex();

		internal override ISettingsStore OpenContainer(string id)
		{
			OpenedContainers++;
			return inner.OpenContainer(id);
		}

		internal override void DeleteContainer(string id) => inner.DeleteContainer(id);
	}
}
