using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml
{
	// A style's {StaticResource} setters resolve where the style is declared, whichever style ends up applying them;
	// its {ThemeResource} setters resolve from the element's tree. A cleared local value reads the value back the same way.
	[TestClass]
	[RunsOnUIThread]
	public class Given_Style_ResourceScope
	{
		private const string Namespaces = """
			xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
			xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
			""";

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_Explicit_Style_Uses_Framework_Key_From_Page()
		{
			using var _ = UITestHelper.ResetWindowContent();
			var root = await LoadAsync($$"""
				<Grid {{Namespaces}}>
					<Grid.Resources>
						<Thickness x:Key="ButtonPadding">20</Thickness>
						<Thickness x:Key="MyPadding">20</Thickness>
						<Style x:Key="S1" TargetType="Button">
							<Setter Property="Padding" Value="{StaticResource ButtonPadding}" />
						</Style>
						<Style x:Key="S2" TargetType="Button">
							<Setter Property="Padding" Value="{StaticResource MyPadding}" />
						</Style>
					</Grid.Resources>
					<StackPanel>
						<Button x:Name="B1" Content="A" Style="{StaticResource S1}" />
						<Button x:Name="B2" Content="B" Style="{StaticResource S2}" />
					</StackPanel>
				</Grid>
				""");

			Assert.AreEqual(new Thickness(20), Padding(root, "B1"), "framework key defined by the page");
			Assert.AreEqual(new Thickness(20), Padding(root, "B2"), "app-only key defined by the page");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_Local_Value_Cleared_Explicit_Style_Value_Returns()
		{
			using var _ = UITestHelper.ResetWindowContent();
			var root = await LoadAsync($$"""
				<Grid {{Namespaces}}>
					<Grid.Resources>
						<Thickness x:Key="ButtonPadding">20</Thickness>
						<Thickness x:Key="MyPadding">20</Thickness>
						<Style x:Key="S1" TargetType="Button">
							<Setter Property="Padding" Value="{StaticResource ButtonPadding}" />
						</Style>
						<Style x:Key="S2" TargetType="Button">
							<Setter Property="Padding" Value="{StaticResource MyPadding}" />
						</Style>
					</Grid.Resources>
					<StackPanel>
						<Button x:Name="B1" Content="A" Style="{StaticResource S1}" />
						<Button x:Name="B2" Content="B" Style="{StaticResource S2}" />
					</StackPanel>
				</Grid>
				""");

			foreach (var name in new[] { "B1", "B2" })
			{
				var button = (Button)root.FindName(name);
				button.Padding = new Thickness(5);
				button.ClearValue(Control.PaddingProperty);
			}

			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(new Thickness(20), Padding(root, "B1"), "framework key defined by the page");
			Assert.AreEqual(new Thickness(20), Padding(root, "B2"), "app-only key defined by the page");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_Explicit_Style_Uses_Framework_Key_From_Application()
		{
			using var _ = UITestHelper.ResetWindowContent();
			var expected = (Thickness)Application.Current.Resources["ButtonPadding"];

			var root = await LoadAsync($$"""
				<Grid {{Namespaces}}>
					<Grid.Resources>
						<Style x:Key="S1" TargetType="Button">
							<Setter Property="Padding" Value="{StaticResource ButtonPadding}" />
						</Style>
					</Grid.Resources>
					<Button x:Name="B1" Content="A" Style="{StaticResource S1}" />
				</Grid>
				""");

			Assert.AreEqual(expected, Padding(root, "B1"));
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_Explicit_Style_Uses_Framework_Key_Overridden_In_Application()
		{
			using var _ = UITestHelper.ResetWindowContent();
			Application.Current.Resources["ButtonPadding"] = new Thickness(40);

			try
			{
				var root = await LoadAsync($$"""
					<Grid {{Namespaces}}>
						<Grid.Resources>
							<Style x:Key="S1" TargetType="Button">
								<Setter Property="Padding" Value="{StaticResource ButtonPadding}" />
							</Style>
						</Grid.Resources>
						<Button x:Name="B1" Content="A" Style="{StaticResource S1}" />
					</Grid>
					""");

				Assert.AreEqual(new Thickness(40), Padding(root, "B1"));
			}
			finally
			{
				Application.Current.Resources.Remove("ButtonPadding");
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_Explicit_Style_Key_Also_In_Element_Resources()
		{
			using var _ = UITestHelper.ResetWindowContent();
			var root = await LoadAsync($$"""
				<Grid {{Namespaces}}>
					<Grid.Resources>
						<Thickness x:Key="ButtonPadding">20</Thickness>
						<Thickness x:Key="MyPadding">20</Thickness>
						<Style x:Key="S1" TargetType="Button">
							<Setter Property="Padding" Value="{StaticResource ButtonPadding}" />
						</Style>
						<Style x:Key="S2" TargetType="Button">
							<Setter Property="Padding" Value="{StaticResource MyPadding}" />
						</Style>
					</Grid.Resources>
					<StackPanel>
						<Button x:Name="B1" Content="A" Style="{StaticResource S1}">
							<Button.Resources>
								<Thickness x:Key="ButtonPadding">30</Thickness>
							</Button.Resources>
						</Button>
						<Button x:Name="B2" Content="B" Style="{StaticResource S2}">
							<Button.Resources>
								<Thickness x:Key="MyPadding">30</Thickness>
							</Button.Resources>
						</Button>
					</StackPanel>
				</Grid>
				""");

			Assert.AreEqual(new Thickness(20), Padding(root, "B1"), "framework key");
			Assert.AreEqual(new Thickness(20), Padding(root, "B2"), "app-only key");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_Explicit_Style_Declared_In_Merged_Dictionary()
		{
			using var _ = UITestHelper.ResetWindowContent();
			var root = await LoadAsync($$"""
				<Grid {{Namespaces}}>
					<Grid.Resources>
						<ResourceDictionary>
							<ResourceDictionary.MergedDictionaries>
								<ResourceDictionary>
									<Thickness x:Key="ButtonPadding">30</Thickness>
									<Style x:Key="S1" TargetType="Button">
										<Setter Property="Padding" Value="{StaticResource ButtonPadding}" />
									</Style>
								</ResourceDictionary>
							</ResourceDictionary.MergedDictionaries>
							<Thickness x:Key="ButtonPadding">20</Thickness>
						</ResourceDictionary>
					</Grid.Resources>
					<Button x:Name="B1" Content="A" Style="{StaticResource S1}" />
				</Grid>
				""");

			Assert.AreEqual(new Thickness(30), Padding(root, "B1"));
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_Implicit_Style_Uses_Framework_Key_From_Page()
		{
			using var _ = UITestHelper.ResetWindowContent();
			var root = await LoadAsync($$"""
				<Grid {{Namespaces}}>
					<Grid.Resources>
						<Thickness x:Key="ButtonPadding">20</Thickness>
						<Style TargetType="Button">
							<Setter Property="Padding" Value="{StaticResource ButtonPadding}" />
						</Style>
					</Grid.Resources>
					<Button x:Name="B1" Content="A" />
				</Grid>
				""");

			Assert.AreEqual(new Thickness(20), Padding(root, "B1"));
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_BasedOn_Sibling_Style_Uses_Framework_Key_From_Page()
		{
			using var _ = UITestHelper.ResetWindowContent();
			var root = await LoadAsync($$"""
				<Grid {{Namespaces}}>
					<Grid.Resources>
						<Thickness x:Key="ButtonPadding">20</Thickness>
						<Style x:Key="Base" TargetType="Button">
							<Setter Property="Padding" Value="{StaticResource ButtonPadding}" />
						</Style>
						<Style x:Key="Derived" TargetType="Button" BasedOn="{StaticResource Base}">
							<Setter Property="Margin" Value="{StaticResource ButtonPadding}" />
						</Style>
					</Grid.Resources>
					<Button x:Name="B1" Content="A" Style="{StaticResource Derived}" />
				</Grid>
				""");

			var button = (Button)root.FindName("B1");
			Assert.AreEqual(new Thickness(20), button.Padding, "setter of the base style");
			Assert.AreEqual(new Thickness(20), button.Margin, "setter of the derived style");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_BasedOn_Style_Declared_In_Other_Dictionary()
		{
			using var _ = UITestHelper.ResetWindowContent();
			var root = await LoadAsync($$"""
				<Grid {{Namespaces}}>
					<Grid.Resources>
						<ResourceDictionary>
							<ResourceDictionary.MergedDictionaries>
								<ResourceDictionary>
									<Thickness x:Key="ButtonPadding">30</Thickness>
									<Style x:Key="Base" TargetType="Button">
										<Setter Property="Padding" Value="{StaticResource ButtonPadding}" />
									</Style>
								</ResourceDictionary>
							</ResourceDictionary.MergedDictionaries>
							<Thickness x:Key="ButtonPadding">20</Thickness>
							<Style x:Key="Derived" TargetType="Button" BasedOn="{StaticResource Base}">
								<Setter Property="Margin" Value="{StaticResource ButtonPadding}" />
							</Style>
						</ResourceDictionary>
					</Grid.Resources>
					<Button x:Name="B1" Content="A" Style="{StaticResource Derived}" />
				</Grid>
				""");

			var button = (Button)root.FindName("B1");
			Assert.AreEqual(new Thickness(30), button.Padding, "setter of the base style");
			Assert.AreEqual(new Thickness(20), button.Margin, "setter of the derived style");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_BasedOn_Framework_Style_And_Page_Defines_Its_Key()
		{
			using var _ = UITestHelper.ResetWindowContent();
			var expected = (Thickness)Application.Current.Resources["ButtonPadding"];

			var root = await LoadAsync($$"""
				<Grid {{Namespaces}}>
					<Grid.Resources>
						<Thickness x:Key="ButtonPadding">20</Thickness>
						<Style x:Key="Derived" TargetType="Button" BasedOn="{StaticResource DefaultButtonStyle}">
							<Setter Property="Margin" Value="{StaticResource ButtonPadding}" />
						</Style>
					</Grid.Resources>
					<Button x:Name="B1" Content="A" Style="{StaticResource Derived}" />
				</Grid>
				""");

			var button = (Button)root.FindName("B1");
			Assert.AreEqual(expected, button.Padding, "setter of the framework's style");
			Assert.AreEqual(new Thickness(20), button.Margin, "setter of the page's style");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_ThemeResource_Setter_Key_In_Style_Scope_And_Element()
		{
			// A {ThemeResource} setter resolves from the element's tree, on WinUI as here, at load, after a cleared
			// local value and across a theme change.
			using var _ = UITestHelper.ResetWindowContent();
			var root = await LoadAsync($$"""
				<Grid {{Namespaces}} RequestedTheme="Light">
					<Grid.Resources>
						<ResourceDictionary>
							<ResourceDictionary.ThemeDictionaries>
								<ResourceDictionary x:Key="Light">
									<Thickness x:Key="ButtonPadding">20</Thickness>
								</ResourceDictionary>
								<ResourceDictionary x:Key="Dark">
									<Thickness x:Key="ButtonPadding">21</Thickness>
								</ResourceDictionary>
							</ResourceDictionary.ThemeDictionaries>
							<Style x:Key="S1" TargetType="Button">
								<Setter Property="Padding" Value="{ThemeResource ButtonPadding}" />
							</Style>
						</ResourceDictionary>
					</Grid.Resources>
					<Button x:Name="B1" Content="A" Style="{StaticResource S1}">
						<Button.Resources>
							<ResourceDictionary>
								<ResourceDictionary.ThemeDictionaries>
									<ResourceDictionary x:Key="Light">
										<Thickness x:Key="ButtonPadding">30</Thickness>
									</ResourceDictionary>
									<ResourceDictionary x:Key="Dark">
										<Thickness x:Key="ButtonPadding">31</Thickness>
									</ResourceDictionary>
								</ResourceDictionary.ThemeDictionaries>
							</ResourceDictionary>
						</Button.Resources>
					</Button>
				</Grid>
				""");

			Assert.AreEqual(new Thickness(30), Padding(root, "B1"), "light");
			await ClearLocalPaddingAsync(root, "B1");
			Assert.AreEqual(new Thickness(30), Padding(root, "B1"), "light, local value cleared");

			root.RequestedTheme = ElementTheme.Dark;
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(new Thickness(31), Padding(root, "B1"), "dark");
			await ClearLocalPaddingAsync(root, "B1");
			Assert.AreEqual(new Thickness(31), Padding(root, "B1"), "dark, local value cleared");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_ThemeResource_Style_Declared_In_Merged_Dictionary()
		{
			using var _ = UITestHelper.ResetWindowContent();
			var root = await LoadAsync($$"""
				<Grid {{Namespaces}} RequestedTheme="Light">
					<Grid.Resources>
						<ResourceDictionary>
							<ResourceDictionary.MergedDictionaries>
								<ResourceDictionary>
									<Thickness x:Key="ButtonPadding">30</Thickness>
									<Style x:Key="S1" TargetType="Button">
										<Setter Property="Padding" Value="{ThemeResource ButtonPadding}" />
									</Style>
								</ResourceDictionary>
							</ResourceDictionary.MergedDictionaries>
							<Thickness x:Key="ButtonPadding">20</Thickness>
						</ResourceDictionary>
					</Grid.Resources>
					<Button x:Name="B1" Content="A" Style="{StaticResource S1}" />
				</Grid>
				""");

			Assert.AreEqual(new Thickness(20), Padding(root, "B1"), "load");
			await ClearLocalPaddingAsync(root, "B1");
			Assert.AreEqual(new Thickness(20), Padding(root, "B1"), "local value cleared");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_ThemeResource_Setter_Key_From_Page_Local_Value_Cleared()
		{
			using var _ = UITestHelper.ResetWindowContent();
			var root = await LoadAsync($$"""
				<Grid {{Namespaces}}>
					<Grid.Resources>
						<Thickness x:Key="ButtonPadding">20</Thickness>
						<Style x:Key="S1" TargetType="Button">
							<Setter Property="Padding" Value="{ThemeResource ButtonPadding}" />
						</Style>
					</Grid.Resources>
					<Button x:Name="B1" Content="A" Style="{StaticResource S1}" />
				</Grid>
				""");

			Assert.AreEqual(new Thickness(20), Padding(root, "B1"), "load");
			await ClearLocalPaddingAsync(root, "B1");
			Assert.AreEqual(new Thickness(20), Padding(root, "B1"), "local value cleared");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_Application_Overrides_Key_Of_Framework_Base_Local_Value_Cleared()
		{
			using var _ = UITestHelper.ResetWindowContent();
			Application.Current.Resources["ControlCornerRadius"] = new CornerRadius(9);
			try
			{
				var root = await LoadAsync($$"""
					<Grid {{Namespaces}}>
						<Grid.Resources>
							<Style x:Key="Derived" TargetType="Button" BasedOn="{StaticResource DefaultButtonStyle}">
								<Setter Property="Margin" Value="3" />
							</Style>
						</Grid.Resources>
						<Button x:Name="B1" Content="A" Style="{StaticResource Derived}" />
					</Grid>
					""");

				var button = (Button)root.FindName("B1");
				Assert.AreEqual(new CornerRadius(9), button.CornerRadius, "load");
				button.CornerRadius = new CornerRadius(1);
				button.ClearValue(Control.CornerRadiusProperty);
				await TestServices.WindowHelper.WaitForIdle();
				Assert.AreEqual(new CornerRadius(9), button.CornerRadius, "local value cleared");
			}
			finally
			{
				Application.Current.Resources.Remove("ControlCornerRadius");
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_Ancestors_Override_Key_Of_Framework_Base_Local_Value_Cleared()
		{
			using var _ = UITestHelper.ResetWindowContent();
			var root = await LoadAsync($$"""
				<Grid {{Namespaces}}>
					<Grid.Resources>
						<CornerRadius x:Key="ControlCornerRadius">7</CornerRadius>
						<Style x:Key="Derived" TargetType="Button" BasedOn="{StaticResource DefaultButtonStyle}">
							<Setter Property="Margin" Value="3" />
						</Style>
					</Grid.Resources>
					<StackPanel>
						<Button x:Name="B1" Content="A" Style="{StaticResource Derived}" />
						<Button x:Name="B2" Content="B" Style="{StaticResource Derived}">
							<Button.Resources>
								<CornerRadius x:Key="ControlCornerRadius">6</CornerRadius>
							</Button.Resources>
						</Button>
					</StackPanel>
				</Grid>
				""");

			foreach (var (name, expected) in new[] { ("B1", 7d), ("B2", 6d) })
			{
				var button = (Button)root.FindName(name);
				Assert.AreEqual(new CornerRadius(expected), button.CornerRadius, $"{name} load");
				button.CornerRadius = new CornerRadius(1);
				button.ClearValue(Control.CornerRadiusProperty);
				await TestServices.WindowHelper.WaitForIdle();
				Assert.AreEqual(new CornerRadius(expected), button.CornerRadius, $"{name} local value cleared");
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_Template_Declared_In_Merged_Dictionary()
		{
			using var _ = UITestHelper.ResetWindowContent();
			var root = await LoadAsync($$"""
				<Grid {{Namespaces}}>
					<Grid.Resources>
						<ResourceDictionary>
							<ResourceDictionary.MergedDictionaries>
								<ResourceDictionary>
									<Thickness x:Key="TemplatePadding">30</Thickness>
									<Thickness x:Key="LazyPadding">32</Thickness>
									<ControlTemplate x:Key="T1" TargetType="ContentControl">
										<Grid x:Name="TemplateRoot">
											<Border x:Name="Bd" Padding="{StaticResource TemplatePadding}" />
											<Border x:Name="Lazy" x:Load="False" Padding="{StaticResource LazyPadding}" />
										</Grid>
									</ControlTemplate>
								</ResourceDictionary>
							</ResourceDictionary.MergedDictionaries>
							<Thickness x:Key="TemplatePadding">20</Thickness>
							<Thickness x:Key="LazyPadding">22</Thickness>
						</ResourceDictionary>
					</Grid.Resources>
					<ContentControl x:Name="C1" Template="{StaticResource T1}" />
				</Grid>
				""");

			var control = (ContentControl)root.FindName("C1");
			var border = (Border)FindDescendant(control, "Bd");
			Assert.AreEqual(new Thickness(30), border.Padding, "template");

			var lazy = (Border)((FrameworkElement)FindDescendant(control, "TemplateRoot")).FindName("Lazy");
			Assert.AreEqual(new Thickness(32), lazy.Padding, "x:Load");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_Code_Style_BasedOn_Xaml_Style()
		{
			using var _ = UITestHelper.ResetWindowContent();
			var root = (Grid)await LoadAsync($$"""
				<Grid {{Namespaces}}>
					<Grid.Resources>
						<Thickness x:Key="ButtonPadding">20</Thickness>
						<Style x:Key="S1" TargetType="Button">
							<Setter Property="Padding" Value="{StaticResource ButtonPadding}" />
						</Style>
					</Grid.Resources>
					<TextBlock Text="A" />
				</Grid>
				""");

			var style = new Style(typeof(Button)) { BasedOn = (Style)root.Resources["S1"] };
			style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(3)));
			var button = new Button { Content = "B", Style = style };
			root.Children.Add(button);
			await UITestHelper.WaitForLoaded(button);

			Assert.AreEqual(new Thickness(20), button.Padding, "load");
			button.Padding = new Thickness(1);
			button.ClearValue(Control.PaddingProperty);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(new Thickness(20), button.Padding, "local value cleared");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_Style_Declared_In_Dictionary_Loaded_On_Its_Own()
		{
			using var _ = UITestHelper.ResetWindowContent();
			var dictionary = (ResourceDictionary)XamlReader.Load($$"""
				<ResourceDictionary {{Namespaces}}>
					<Thickness x:Key="ButtonPadding">30</Thickness>
					<Style x:Key="S1" TargetType="Button">
						<Setter Property="Padding" Value="{StaticResource ButtonPadding}" />
					</Style>
				</ResourceDictionary>
				""");

			var root = new Grid();
			root.Resources["ButtonPadding"] = new Thickness(20);
			root.Resources.MergedDictionaries.Add(dictionary);
			var button = new Button { Content = "A", Style = (Style)dictionary["S1"] };
			root.Children.Add(button);
			await UITestHelper.Load(root);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(new Thickness(30), button.Padding);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_Resource_Uses_Framework_Key_Defined_Before_It()
		{
			using var _ = UITestHelper.ResetWindowContent();
			var root = await LoadAsync($$"""
				<Grid {{Namespaces}}>
					<Grid.Resources>
						<Color x:Key="SystemAccentColor">#FFFF0000</Color>
						<SolidColorBrush x:Key="AccentBrush" Color="{StaticResource SystemAccentColor}" />
						<Style x:Key="S1" TargetType="Button">
							<Setter Property="Background">
								<Setter.Value>
									<SolidColorBrush Color="{StaticResource SystemAccentColor}" />
								</Setter.Value>
							</Setter>
						</Style>
					</Grid.Resources>
					<Button x:Name="B1" Content="A" Style="{StaticResource S1}" />
				</Grid>
				""");

			Assert.AreEqual(Microsoft.UI.Colors.Red, ((SolidColorBrush)root.Resources["AccentBrush"]).Color, "resource");
			Assert.AreEqual(Microsoft.UI.Colors.Red, ((SolidColorBrush)((Button)root.FindName("B1")).Background).Color, "setter value");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_Style_Shared_Under_Different_Resources()
		{
			using var _ = UITestHelper.ResetWindowContent();
			var root = await LoadAsync($$"""
				<Grid {{Namespaces}}>
					<Grid.Resources>
						<Thickness x:Key="ButtonPadding">20</Thickness>
						<Style x:Key="S1" TargetType="Button">
							<Setter Property="Padding" Value="{StaticResource ButtonPadding}" />
						</Style>
					</Grid.Resources>
					<StackPanel>
						<StackPanel>
							<StackPanel.Resources>
								<Thickness x:Key="ButtonPadding">30</Thickness>
							</StackPanel.Resources>
							<Button x:Name="B1" Content="A" Style="{StaticResource S1}" />
						</StackPanel>
						<StackPanel>
							<StackPanel.Resources>
								<Thickness x:Key="ButtonPadding">40</Thickness>
							</StackPanel.Resources>
							<Button x:Name="B2" Content="B" Style="{StaticResource S1}" />
						</StackPanel>
					</StackPanel>
				</Grid>
				""");

			Assert.AreEqual(new Thickness(20), Padding(root, "B1"));
			Assert.AreEqual(new Thickness(20), Padding(root, "B2"));
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_Compiled_Explicit_Style_Uses_Framework_Key_From_Page()
		{
			using var _ = UITestHelper.ResetWindowContent();
			var control = new Style_ResourceScope_Control();
			await UITestHelper.Load(control);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(new Thickness(20), control.B1.Padding, "framework key defined by the page");
			Assert.AreEqual(new Thickness(20), control.B2.Padding, "app-only key defined by the page");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26928")]
		public async Task When_Compiled_ThemeResource_Setter_Local_Value_Cleared()
		{
			// Compiled {ThemeResource} setters keep their key in every build, so the cleared value is read back too.
			using var _ = UITestHelper.ResetWindowContent();
			var control = new Style_ResourceScope_Control();
			await UITestHelper.Load(control);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(new Thickness(20), control.B3.Padding, "load");
			control.B3.Padding = new Thickness(1);
			control.B3.ClearValue(Control.PaddingProperty);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(new Thickness(20), control.B3.Padding, "local value cleared");
		}

		private static async Task<FrameworkElement> LoadAsync(string xaml)
		{
			var root = (FrameworkElement)XamlReader.Load(xaml);
			await UITestHelper.Load(root);
			await TestServices.WindowHelper.WaitForIdle();
			return root;
		}

		private static Thickness Padding(FrameworkElement root, string name)
			=> ((Control)root.FindName(name)).Padding;

		private static async Task ClearLocalPaddingAsync(FrameworkElement root, string name)
		{
			var control = (Control)root.FindName(name);
			control.Padding = new Thickness(1);
			control.ClearValue(Control.PaddingProperty);
			await TestServices.WindowHelper.WaitForIdle();
		}

		private static DependencyObject FindDescendant(DependencyObject parent, string name)
		{
			for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
			{
				var child = VisualTreeHelper.GetChild(parent, i);
				if ((child as FrameworkElement)?.Name == name)
				{
					return child;
				}

				if (FindDescendant(child, name) is { } found)
				{
					return found;
				}
			}

			return null;
		}
	}
}
