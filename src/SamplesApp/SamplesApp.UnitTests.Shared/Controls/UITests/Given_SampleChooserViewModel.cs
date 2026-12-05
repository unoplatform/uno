#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using SampleControl.Presentation;
using Uno.UI.RuntimeTests;
using Uno.UI.Samples.Tests;

namespace SamplesApp.Tests;

[TestClass]
// The SamplesApp runner and shell UI only matter on Uno heads.
[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
[RunsOnUIThread]
public class Given_SampleChooserViewModel
{
	[TestMethod]
	public async Task When_ThemeChanged_All_Theme_Flags_Notify()
	{
		var vm = SampleChooserViewModel.Instance;
		List<string?> raised = new();
		void OnChanged(object? sender, PropertyChangedEventArgs e) => raised.Add(e.PropertyName);

		// Keeps the theme flips out of the persisted Shell.Theme when run from the in-app runner.
		var wasAutomation = vm.IsAutomationRun;
		vm.IsAutomationRun = true;
		vm.IsAppThemeLight = true;
		vm.PropertyChanged += OnChanged;
		try
		{
			vm.IsAppThemeDark = true;

			CollectionAssert.IsSubsetOf(
				new[] { nameof(vm.IsAppThemeDark), nameof(vm.IsAppThemeLight), nameof(vm.IsAppThemeSystem) },
				raised);
		}
		finally
		{
			vm.PropertyChanged -= OnChanged;
			vm.IsAppThemeLight = true;
			vm.IsAutomationRun = wasAutomation;
			await TestServices.WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
	public async Task When_Favorites_Load_For_All_Samples_Library_Keeps_Selected_Category()
	{
		var vm = SampleChooserViewModel.Instance;
		var previous = vm.SelectedCategory;
		var category = vm.Categories.First(c => !c.Equals(previous) && c.Count > 1);

		try
		{
			vm.SelectedCategory = category;

			// The startup load flags favorites across every sample.
			await vm.GetFavoriteSamples(CancellationToken.None, getAllSamples: true);

			CollectionAssert.AreEquivalent(category.SamplesContent.ToList(), vm.SampleContents);
		}
		finally
		{
			vm.SelectedCategory = previous;
			await TestServices.WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
	public async Task When_No_Category_Is_Browsed_Favorite_Toggle_Persists()
	{
		var vm = SampleChooserViewModel.Instance;
		var sample = vm.CurrentSelectedSample;
		Assert.IsNotNull(sample);

		var previousCategory = vm.SelectedCategory;
		var previousContents = vm.SampleContents;
		var initial = vm.FavoriteSamples?.Contains(sample) ?? false;

		try
		{
			// The state of a fresh start, before the library is opened on a category.
			vm.SelectedCategory = null;
			vm.SampleContents = null;

			vm.ToggleFavoriteCommand.Execute(sample);
			await TestServices.WindowHelper.WaitFor(() => (vm.FavoriteSamples?.Contains(sample) ?? false) != initial, timeoutMS: 5000);
		}
		finally
		{
			if ((vm.FavoriteSamples?.Contains(sample) ?? false) != initial)
			{
				vm.ToggleFavoriteCommand.Execute(sample);
				await TestServices.WindowHelper.WaitFor(() => (vm.FavoriteSamples?.Contains(sample) ?? false) == initial, timeoutMS: 5000);
			}

			vm.SelectedCategory = previousCategory;
			vm.SampleContents = previousContents;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25304")]
	public async Task When_Favorite_Toggled_Outside_Selected_Category_Star_Follows()
	{
		var vm = SampleChooserViewModel.Instance;
		var previousCategory = vm.SelectedCategory;
		var category = vm.Categories.First(c => !c.Equals(previousCategory) && c.Count > 0);
		var sample = category.SamplesContent.First();
		var other = vm.Categories.First(c => !c.Equals(category) && !c.SamplesContent.Contains(sample));
		var initial = vm.FavoriteSamples?.Contains(sample) ?? false;

		try
		{
			vm.SelectedCategory = other;
			await TestServices.WindowHelper.WaitForIdle();

			for (var i = 0; i < 2; i++)
			{
				var expected = !(vm.FavoriteSamples?.Contains(sample) ?? false);
				vm.ToggleFavoriteCommand.Execute(sample);
				await TestServices.WindowHelper.WaitFor(() => (vm.FavoriteSamples?.Contains(sample) ?? false) == expected, timeoutMS: 5000);

				Assert.AreEqual(expected, sample.IsFavorite);
			}
		}
		finally
		{
			if ((vm.FavoriteSamples?.Contains(sample) ?? false) != initial)
			{
				vm.ToggleFavoriteCommand.Execute(sample);
				await TestServices.WindowHelper.WaitFor(() => (vm.FavoriteSamples?.Contains(sample) ?? false) == initial, timeoutMS: 5000);
			}

			vm.SelectedCategory = previousCategory;
			await TestServices.WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
	public async Task When_Runtime_Test_Runner_Is_Missing_Run_Fails()
	{
		var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.xml");

		var exitCode = await SampleChooserViewModel.Instance.RunRuntimeTestsCore(
			CancellationToken.None,
			path,
			_ => Task.FromResult<UnitTestsControl>(null!));

		Assert.AreEqual(1, exitCode);
		Assert.IsFalse(File.Exists(path));
	}

	[TestMethod]
	public async Task When_Runtime_Test_Runner_Throws_Run_Fails()
	{
		var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.xml");

		var exitCode = await SampleChooserViewModel.Instance.RunRuntimeTestsCore(
			CancellationToken.None,
			path,
			_ => throw new InvalidOperationException("Runner unavailable"));

		Assert.AreEqual(1, exitCode);
		Assert.IsFalse(File.Exists(path));
	}
}
