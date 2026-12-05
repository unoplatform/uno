using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.UI;
using Windows.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Microsoft.UI.Xaml.Controls;
using Private.Infrastructure;

#if HAS_UNO
using Uno.UI.Xaml;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_ResourceDictionary
	{
		[TestMethod]
		public async Task When_FrameworkElement_In_Resources_Should_Receive_Loaded_Unloaded()
		{
			var textBlock = new TextBlock();
			var resourceTextBlock = new TextBlock();
			var resourceGrid = new Grid()
			{
				Children =
				{
					resourceTextBlock,
				},
			};
			var grid = new Grid()
			{
				Children =
				{
					textBlock,
				},
				Width = 100,
				Height = 100,
			};

			grid.Resources.Add("MyResourceGridKey", resourceGrid);

			bool wasXamlRootNull = false;
			string result = "";

			resourceTextBlock.Loaded += (_, _) =>
			{
				wasXamlRootNull |= resourceTextBlock.XamlRoot is null;
				result += "ResourceTextBlockLoaded,";
			};
			resourceGrid.Loaded += (_, _) =>
			{
				wasXamlRootNull |= resourceGrid.XamlRoot is null;
				result += "ResourceGridLoaded,";
			};
			textBlock.Loaded += (_, _) =>
			{
				wasXamlRootNull |= textBlock.XamlRoot is null;
				result += "TextBlockLoaded,";
			};

			resourceTextBlock.Unloaded += (_, _) => result += "ResourceTextBlockUnloaded,";
			resourceGrid.Unloaded += (_, _) => result += "ResourceGridUnloaded,";
			textBlock.Unloaded += (_, _) => result += "TextBlockUnloaded,";

			await UITestHelper.Load(grid);

#if WINAPPSDK || UNO_HAS_ENHANCED_LIFECYCLE
			Assert.AreEqual("ResourceTextBlockLoaded,ResourceGridLoaded,TextBlockLoaded,", result);
#else
			Assert.AreEqual("ResourceGridLoaded,ResourceTextBlockLoaded,TextBlockLoaded,", result);
#endif

			await UITestHelper.Load(new Border() { Width = 1, Height = 1 });

#if WINAPPSDK || UNO_HAS_ENHANCED_LIFECYCLE
			Assert.AreEqual("ResourceTextBlockLoaded,ResourceGridLoaded,TextBlockLoaded,ResourceGridUnloaded,ResourceTextBlockUnloaded,TextBlockUnloaded,", result);
#else
			Assert.AreEqual("ResourceTextBlockLoaded,ResourceGridLoaded,TextBlockLoaded,ResourceTextBlockUnloaded,ResourceGridUnloaded,TextBlockUnloaded,", result);
#endif
		}

		[TestMethod]
		public async Task When_FrameworkElement_In_Resources_Then_Removed_Should_Receive_Loaded_Unloaded()
		{
			var textBlock = new TextBlock();
			var resourceTextBlock = new TextBlock();
			var resourceGrid = new Grid()
			{
				Children =
				{
					resourceTextBlock,
				},
			};
			var grid = new Grid()
			{
				Children =
				{
					textBlock,
				},
				Width = 100,
				Height = 100,
			};

			grid.Resources.Add("MyResourceGridKey", resourceGrid);

			string result = "";

			resourceTextBlock.Loaded += (_, _) => result += "ResourceTextBlockLoaded,";
			resourceGrid.Loaded += (_, _) => result += "ResourceGridLoaded,";
			textBlock.Loaded += (_, _) => result += "TextBlockLoaded,";

			resourceTextBlock.Unloaded += (_, _) => result += "ResourceTextBlockUnloaded,";
			resourceGrid.Unloaded += (_, _) => result += "ResourceGridUnloaded,";
			textBlock.Unloaded += (_, _) => result += "TextBlockUnloaded,";

			await UITestHelper.Load(grid);

#if WINAPPSDK || UNO_HAS_ENHANCED_LIFECYCLE
			Assert.AreEqual("ResourceTextBlockLoaded,ResourceGridLoaded,TextBlockLoaded,", result);
#else
			Assert.AreEqual("ResourceGridLoaded,ResourceTextBlockLoaded,TextBlockLoaded,", result);
#endif

			grid.Resources.Remove("MyResourceGridKey");
			await TestServices.WindowHelper.WaitForIdle();

#if WINAPPSDK || UNO_HAS_ENHANCED_LIFECYCLE
			Assert.AreEqual("ResourceTextBlockLoaded,ResourceGridLoaded,TextBlockLoaded,ResourceGridUnloaded,ResourceTextBlockUnloaded,", result);
#else
			Assert.AreEqual("ResourceTextBlockLoaded,ResourceGridLoaded,TextBlockLoaded,ResourceTextBlockUnloaded,ResourceGridUnloaded,", result);
#endif

			await UITestHelper.Load(new Border() { Width = 1, Height = 1 });

#if WINAPPSDK || UNO_HAS_ENHANCED_LIFECYCLE
			Assert.AreEqual("ResourceTextBlockLoaded,ResourceGridLoaded,TextBlockLoaded,ResourceGridUnloaded,ResourceTextBlockUnloaded,TextBlockUnloaded,", result);
#else
			Assert.AreEqual("ResourceTextBlockLoaded,ResourceGridLoaded,TextBlockLoaded,ResourceTextBlockUnloaded,ResourceGridUnloaded,TextBlockUnloaded,", result);
#endif
		}

		[TestMethod]
		public void When_Key_Overwritten()
		{
			const string key = "TestKey";
			const string originalValue = "original";
			const string newValue = "newValue";

			var resourceDictionary = new ResourceDictionary();
			resourceDictionary[key] = originalValue;
			resourceDictionary[key] = newValue;

			Assert.AreEqual(newValue, resourceDictionary[key]);
		}

		[TestMethod]
		public async Task When_ResourceDictionary_DP()
		{
			var SUT = new When_ResourceDictionary_DP();
			await UITestHelper.Load(SUT);
			var resourceDictionary = MyClass.GetX(SUT.MyButton);
			Assert.HasCount(2, resourceDictionary);
			Assert.AreEqual(Colors.Yellow, (Color)resourceDictionary["PrimaryColor"]);
			Assert.AreEqual(Colors.Red, (Color)resourceDictionary["SecondaryColor"]);
		}

#if HAS_UNO // uses uno specifics code
		[TestMethod]
		public void When_LinkedResDict_ThemeUpdated()
		{
			const string TestBrush = nameof(TestBrush);
			const string TestThemeColor = nameof(TestThemeColor);
			const string Light = nameof(Light);
			const string Dark = nameof(Dark);

			// Drive the active theme through the application theme: on enhanced-lifecycle targets the
			// resolution leaf reads FrameworkTheming.GetBaseTheme() (the core slot aside), matching WinUI's
			// EnsureActiveThemeDictionary (Resources.cpp:764-768) — the retired Themes.Active test hook
			// (SetActiveTheme) no longer affects lookups there.
			var originalTheme = Application.Current.RequestedTheme;
			var wasExplicit = Application.Current.IsThemeSetExplicitly;
			try
			{
				// setup
				Application.Current.SetExplicitRequestedTheme(ApplicationTheme.Light);

				// initialize source res-dict
				var parserContext = new XamlParseContext();
				var dontcare = new object();
				var source = new ResourceDictionary()
				{
					IsParsing = true,
					ThemeDictionaries =
					{
						[Light] = new WeakResourceInitializer(dontcare, that => new ResourceDictionary { [TestThemeColor] = Colors.Red, }),
						[Dark] = new WeakResourceInitializer(dontcare, that => new ResourceDictionary { [TestThemeColor] = Colors.Blue, }),
					},
					[TestBrush] = new WeakResourceInitializer(dontcare, that =>
					{
						var brush = new SolidColorBrush();
						ResourceResolverSingleton.Instance.ApplyResource(brush, SolidColorBrush.ColorProperty, TestThemeColor, true, false, parserContext);

						return brush;
					})
				};
				source.CreationComplete();

				// making a copy from source
				var copy = new ResourceDictionary();
				copy.CopyFrom(source);

				// retrieve the "TestBrush" from each res-dict while also materializing it in both the source and in the copy
				var materialized1 = (SolidColorBrush)source[TestBrush];
				var materialized2 = (SolidColorBrush)copy[TestBrush];
				var materialized2Color = materialized2.Color;

				// set active theme and update the copy res-dict
				Application.Current.SetExplicitRequestedTheme(ApplicationTheme.Dark);
				copy.UpdateThemeBindings(Microsoft.UI.Xaml.Data.ResourceUpdateReason.ThemeResource);

				// retrieve the "TestBrush" again from each res-dict
				var materialized3 = (SolidColorBrush)source[TestBrush];
				var materialized4 = (SolidColorBrush)copy[TestBrush];

				// validation
				Assert.IsFalse(ReferenceEquals(materialized1, materialized2)); // we are expecting these to be different, as the CopyFrom should copy them as WeakResourceInitializer...
				Assert.IsFalse(ReferenceEquals(materialized3, materialized4)); // ^same
				Assert.AreNotEqual(materialized2Color, materialized4.Color); // check the theme change is actually applied (otherwise it would void the next check)
				Assert.AreEqual(materialized3.Color, materialized4.Color); // check the theme change is propagated to the source res-dict
			}
			finally
			{
				// clean up
				if (wasExplicit)
				{
					Application.Current.SetExplicitRequestedTheme(originalTheme);
				}
				else
				{
					Application.Current.SetExplicitRequestedTheme(null);
				}
			}
		}

		[TestMethod]
		public void When_Key_Added_Then_NotFound_Cleared()
		{
			var resourceDictionary = new ResourceDictionary();

			Assert.IsFalse(resourceDictionary.TryGetValue("Key1", out var res1, shouldCheckSystem: false));
			resourceDictionary["Key1"] = "Value1";
			Assert.IsTrue(resourceDictionary.TryGetValue("Key1", out var res2, shouldCheckSystem: false));
		}

		[TestMethod]
		public void When_Merged_Dictionary_Added_Then_NotFound_Cleared()
		{
			var resourceDictionary = new ResourceDictionary();

			Assert.IsFalse(resourceDictionary.TryGetValue("Key1", out var res1, shouldCheckSystem: false));

			var m1 = new ResourceDictionary();
			m1["Key1"] = "Value1";

			resourceDictionary.MergedDictionaries.Add(m1);

			Assert.IsTrue(resourceDictionary.TryGetValue("Key1", out var res2, shouldCheckSystem: false));
		}

		[TestMethod]
		public void When_Merged_Dictionary_Key_Added_Then_NotFound_Cleared()
		{
			var resourceDictionary = new ResourceDictionary();

			Assert.IsFalse(resourceDictionary.TryGetValue("Key1", out var res1, shouldCheckSystem: false));

			var m1 = new ResourceDictionary();
			resourceDictionary.MergedDictionaries.Add(m1);

			Assert.IsFalse(resourceDictionary.TryGetValue("Key1", out var res2, shouldCheckSystem: false));

			m1["Key1"] = "Value1";

			Assert.IsTrue(resourceDictionary.TryGetValue("Key1", out var res3, shouldCheckSystem: false));
		}

		[TestMethod]
		public void When_Theme_Dictionary_Key_Added_Then_NotFound_Cleared()
		{
			// This test exercises the not-found-cache invalidation for theme-dictionary keys. The lookup
			// resolves against the active theme, and the key is added to the "Light" sub-dictionary, so pin
			// the application theme to Light to keep the test deterministic regardless of the host OS theme
			// (otherwise it spuriously fails on a Dark OS, where TryGetValue resolves the Dark sub-dictionary).
			// Driven through Application.RequestedTheme: the resolution leaf reads FrameworkTheming on
			// enhanced-lifecycle targets, so the retired Themes.Active hook no longer affects lookups there.
			var originalTheme = Application.Current.RequestedTheme;
			var wasExplicit = Application.Current.IsThemeSetExplicitly;
			try
			{
				Application.Current.SetExplicitRequestedTheme(ApplicationTheme.Light);

				var resourceDictionary = new ResourceDictionary();

				Assert.IsFalse(resourceDictionary.TryGetValue("Key1", out var res1, shouldCheckSystem: false));

				var m1 = new ResourceDictionary();
				resourceDictionary.ThemeDictionaries["Light"] = m1;

				Assert.IsFalse(resourceDictionary.TryGetValue("Key1", out var res2, shouldCheckSystem: false));

				m1["Key1"] = "Value1";

				Assert.IsTrue(resourceDictionary.TryGetValue("Key1", out var res3, shouldCheckSystem: false));
			}
			finally
			{
				if (wasExplicit)
				{
					Application.Current.SetExplicitRequestedTheme(originalTheme);
				}
				else
				{
					Application.Current.SetExplicitRequestedTheme(null);
				}
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26831")]
		[DataRow("framework", true, "app", DisplayName = "Framework dictionary, key in app resources: app value")]
		[DataRow("framework", false, "own", DisplayName = "Framework dictionary, key not in app resources: own value")]
		[DataRow("other", true, "own", DisplayName = "App or library dictionary: own value")]
		[DataRow("frameworkTheme", true, "app", DisplayName = "Framework theme dictionary, key in app resources: app value")]
		[DataRow("localAhead", true, "local", DisplayName = "Element dictionary ahead of the framework one: its value")]
		[DataRow("appWrongType", true, "own", DisplayName = "App value of another type: own value")]
		[DataRow("frameworkKeyed", true, "own", DisplayName = "Keyed framework resource, top-level key in app resources: own value")]
		[DataRow("frameworkKeyedTheme", true, "app", DisplayName = "Keyed framework resource, theme dictionary key in app resources: app value")]
		public void When_StaticResource_In_Framework_Dictionary_Is_In_App_Resources(string setup, bool isInAppResources, string expected)
		{
			// Uno.UI's Generic.xaml resolves {StaticResource} in its own dictionary first. As on WinUI, a key that the
			// application also defines (XamlControlsResources' ButtonPadding, for example) takes the application's value
			// when an implicit framework style reads it, or when the framework has it in a theme dictionary.
			const string Key = "Given_ResourceDictionary_FrameworkOverride_Padding";
			var appValue = new Thickness(11, 5, 11, 6);
			var ownValue = new Thickness(8, 4, 8, 5);
			var localValue = new Thickness(1, 2, 3, 4);
			var appResources = Application.Current.Resources;
			if (isInAppResources)
			{
				appResources[Key] = setup == "appWrongType" ? new SolidColorBrush(Colors.Red) : appValue;
			}

			try
			{
				var dictionary = new ResourceDictionary { IsSystemDictionary = setup != "other" };
				if (setup is "frameworkTheme" or "frameworkKeyedTheme")
				{
					dictionary.ThemeDictionaries["Light"] = new ResourceDictionary { [Key] = ownValue };
					dictionary.ThemeDictionaries["Dark"] = new ResourceDictionary { [Key] = ownValue };
				}
				else
				{
					dictionary[Key] = ownValue;
				}

				// A template-local dictionary (Grid.Resources inside a framework template) comes ahead in the scope.
				var local = new ResourceDictionary { [Key] = localValue };

				// The shape of XAML-generated code: a lazy style whose setter resolves the {StaticResource} when the style is first read.
				object styleKey = setup.StartsWith("frameworkKeyed", System.StringComparison.Ordinal) ? "Style" : typeof(Button);
				dictionary[styleKey] = new WeakResourceInitializer(dictionary, _ =>
				{
					if (setup == "localAhead")
					{
						ResourceResolver.PushSourceToScope(local);
					}

					try
					{
						return new Style(typeof(Button))
						{
							Setters =
							{
								new Setter(Control.PaddingProperty, (Thickness)ResourceResolverSingleton.Instance.ResolveResourceStatic(Key, typeof(Thickness), context: null)),
							},
						};
					}
					finally
					{
						if (setup == "localAhead")
						{
							ResourceResolver.PopSourceFromScope();
						}
					}
				});

				var setter = (Setter)((Style)dictionary[styleKey]).Setters[0];

				Assert.AreEqual(expected switch { "app" => appValue, "local" => localValue, _ => ownValue }, setter.Value);
			}
			finally
			{
				appResources.Remove(Key);
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26831")]
		[DataRow("indexer", DisplayName = "Theme dictionary set through the indexer")]
		[DataRow("lazy", DisplayName = "Lazy theme dictionary read through the indexer")]
		[DataRow("copyFrom", DisplayName = "Lazy theme dictionary copied from another dictionary")]
		public void When_Framework_Theme_Dictionary_Not_Looked_Up_Then_App_Value(string setup)
		{
			// A framework theme dictionary is one from the moment it is put in ThemeDictionaries, as on WinUI
			// (CResourceDictionary::Add): its resources take the application's value of a key without a theme lookup first.
			const string Key = "Given_ResourceDictionary_FrameworkThemeOverride_Padding";
			var appValue = new Thickness(11, 5, 11, 6);
			var ownValue = new Thickness(8, 4, 8, 5);
			var appResources = Application.Current.Resources;
			appResources[Key] = appValue;

			try
			{
				ResourceDictionary CreateThemeDictionary()
				{
					var themeDictionary = new ResourceDictionary { IsSystemDictionary = true, [Key] = ownValue };
					// The shape of XAML-generated code: a lazy style whose setter resolves the {StaticResource} when the style is first read.
					themeDictionary["Style"] = new WeakResourceInitializer(themeDictionary, _ => new Style(typeof(Button))
					{
						Setters =
						{
							new Setter(Control.PaddingProperty, (Thickness)ResourceResolverSingleton.Instance.ResolveResourceStatic(Key, typeof(Thickness), context: null)),
						},
					});
					return themeDictionary;
				}

				var dictionary = new ResourceDictionary { IsSystemDictionary = true };
				ResourceDictionary light;
				switch (setup)
				{
					case "indexer":
						light = CreateThemeDictionary();
						dictionary.ThemeDictionaries["Light"] = light;
						break;
					case "lazy":
						dictionary.ThemeDictionaries["Light"] = new WeakResourceInitializer(dictionary, _ => CreateThemeDictionary());
						light = (ResourceDictionary)dictionary.ThemeDictionaries["Light"];
						break;
					default:
						var source = new ResourceDictionary { IsSystemDictionary = true };
						source.ThemeDictionaries["Light"] = new WeakResourceInitializer(source, _ => CreateThemeDictionary());
						dictionary.CopyFrom(source);
						light = (ResourceDictionary)dictionary.ThemeDictionaries["Light"];
						break;
				}

				var setter = (Setter)((Style)light["Style"]).Setters[0];

				Assert.AreEqual(appValue, setter.Value);
			}
			finally
			{
				appResources.Remove(Key);
			}
		}
#endif
	}
}
