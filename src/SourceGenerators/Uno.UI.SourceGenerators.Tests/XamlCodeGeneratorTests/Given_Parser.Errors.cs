using Microsoft.CodeAnalysis.Testing;
using Uno.UI.SourceGenerators.Tests.Verifiers;
using Verify = Uno.UI.SourceGenerators.Tests.Verifiers.XamlSourceGeneratorVerifier;

namespace Uno.UI.SourceGenerators.Tests.Windows_UI_Xaml_Controls.ParserTests;

public partial class Given_Parser
{
	[TestMethod]
	public async Task When_InvalidXaml_Case001()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page x:Class="TestRepro.MainPage" Background="{StaticResource BackgroundColor}" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:sys="using:System">
				
				  <Grid>
				    <Grid.RowDefinitions>
				      <RowDefinition Height="64" />
				      <RowDefinition Height="*" />
				      <RowDefinition Height="48" />
				    </Grid.RowDefinitions>
				    <Grid.ColumnDefinitions>
				      <ColumnDefinition Width="*" />
				      <ColumnDefinition Width="320" />
				    </Grid.ColumnDefinitions>
				
				    <Grid Grid.Row="0" Grid.ColumnSpan="2" Background="{StaticResource PrimaryColor}" Padding="16,16,16,16" VerticalAlignment="Center">
				      <Grid.ColumnDefinitions>
				        <ColumnDefinition Width="*" />
				        <ColumnDefinition Width="Auto" />
				      </Grid.ColumnDefinitions>
				
				      <StackPanel Orientation="Vertical">
				        <TextBlock x:Uid="EmptyPage.Header.Title" Text="{Binding Repo.Name}" Style="{StaticResource MaterialTitleLarge}" Foreground="{StaticResource OnPrimaryColor}" />
				        <TextBlock x:Uid="EmptyPage.Header.Subtitle" Text="{Binding Repo.Description}" Style="{StaticResource MaterialBodySmall}" Foreground="{StaticResource OnPrimaryColor}" Opacity="0.9" />
				      </StackPanel>
				
				      <StackPanel Grid.Column="1" Orientation="Horizontal" HorizontalAlignment="Right" VerticalAlignment="Center" Spacing="12">
				        <Button x:Uid="EmptyPage.Header.Open" Style="{StaticResource MaterialFilledButtonStyle}" Command="{Binding OpenRepoCommand}" MinHeight="40" MinWidth="120" HorizontalAlignment="Right">
				          <StackPanel Orientation="Horizontal" HorizontalAlignment="Center" VerticalAlignment="Center" Spacing="8">
				            <SymbolIcon Symbol="OpenLocal" />
				            <TextBlock Text="Open on GitHub" />
				          </StackPanel>
				        </Button>
				      </StackPanel>
				    </Grid>
				
				    <ScrollViewer Grid.Row="1" Grid.Column="0" Padding="16,16,16,16" HorizontalScrollBarVisibility="Disabled" VerticalScrollBarVisibility="Auto">
				      <StackPanel Orientation="Vertical" Spacing="16" Padding="0,0,0,0">
				          <StackPanel Orientation="Vertical" Spacing="8">
				            <TextBlock Text="{Binding Repo.Name}" Style="{StaticResource MaterialTitleMedium}" />
				            <TextBlock Text="{Binding Repo.Description}" Style="{StaticResource MaterialBodyMedium}" TextWrapping="Wrap" />
				            <StackPanel Orientation="Horizontal" Spacing="8" Justify="SpaceBetween" CounterAxisAlignment="Center">
				              <StackPanel Orientation="Horizontal" Spacing="8">
				                <Button x:Uid="EmptyPage.Hero.Clone" Style="{StaticResource MaterialOutlinedButtonStyle}" Command="{Binding CloneCommand}" MinHeight="40">
				                  <StackPanel Orientation="Horizontal" Spacing="8"><SymbolIcon Symbol="Download" /><TextBlock Text="Clone" /></StackPanel>
				                </Button>
				                <Button x:Uid="EmptyPage.Hero.Star" Style="{StaticResource MaterialOutlinedButtonStyle}" Command="{Binding StarCommand}" MinHeight="40">
				                  <StackPanel Orientation="Horizontal" Spacing="8"><SymbolIcon Symbol="Favorite" /><TextBlock Text="Star" /></StackPanel>
				                </Button>
				              </StackPanel>
				              <StackPanel Orientation="Horizontal" Spacing="8">
				                <Button x:Uid="EmptyPage.Hero.Refresh" Style="{StaticResource MaterialFilledButtonStyle}" Command="{Binding RefreshCommand}" MinHeight="40">
				                  <StackPanel Orientation="Horizontal" Spacing="8"><SymbolIcon Symbol="Sync" /><TextBlock Text="Refresh" /></StackPanel>
				                </Button>
				              </StackPanel>
				            </StackPanel>
				          </StackPanel>
				
				        <ItemsControl ItemsSource="{Binding Metrics}">
				          <ItemsControl.ItemsPanel>
				            <ItemsPanelTemplate>
				              <StackPanel Orientation="Horizontal" Spacing="16" CounterAxisAlignment="Stretch" />
				            </ItemsPanelTemplate>
				          </ItemsControl.ItemsPanel>
				          <ItemsControl.ItemTemplate>
				            <DataTemplate>
				                <StackPanel Orientation="Vertical" Spacing="8">
				                  <TextBlock Text="{Binding Title}" Style="{StaticResource MaterialLabelLarge}" />
				                  <TextBlock Text="{Binding Value}" Style="{StaticResource MaterialTitleLarge}" />
				                  <TextBlock>
				                    <Run Text="{Binding Delta}" />
				                    <Run Text=" " />
				                    <Run Text="{Binding DeltaLabel}" />
				                  </TextBlock>
				                </StackPanel>
				            </DataTemplate>
				          </ItemsControl.ItemTemplate>
				        </ItemsControl>
				
				        <TextBlock Text="Recent Activity" Style="{StaticResource MaterialTitleSmall}" Margin="0,8,0,0" />
				        <ListView ItemsSource="{Binding ActivityItems}" Style="{StaticResource MaterialListViewStyle}" IsItemClickEnabled="True">
				          <ListView.ItemTemplate>
				            <DataTemplate>
				                <Grid>
				                  <Grid.ColumnDefinitions>
				                    <ColumnDefinition Width="*" />
				                    <ColumnDefinition Width="Auto" />
				                  </Grid.ColumnDefinitions>
				                  <StackPanel Orientation="Vertical">
				                    <TextBlock Text="{Binding Title}" Style="{StaticResource MaterialBodyMedium}" TextWrapping="Wrap" />
				                    <TextBlock Text="{Binding Subtitle}" Style="{StaticResource MaterialCaptionSmall}" Opacity="0.8" />
				                  </StackPanel>
				                  <StackPanel Grid.Column="1" Orientation="Horizontal" Spacing="8" VerticalAlignment="Center">
				                    <Button Style="{StaticResource MaterialTextButtonStyle}" Command="{Binding OpenItemCommand RelativeSource={RelativeSource AncestorType=Page}}" CommandParameter="{Binding}" MinHeight="36">
				                      <SymbolIcon Symbol="OpenLocal" />
				                    </Button>
				                    <Button Style="{StaticResource MaterialTextButtonStyle}" Command="{Binding CommentCommand RelativeSource={RelativeSource AncestorType=Page}}" CommandParameter="{Binding}" MinHeight="36">
				                      <SymbolIcon Symbol="Comment" />
				                    </Button>
				                  </StackPanel>
				                </Grid>
				            </DataTemplate>
				          </ListView.ItemTemplate>
				        </ListView>
				      </StackPanel>
				    </ScrollViewer>
				
				    <Border Grid.Row="1" Grid.Column="1" Background="{StaticResource SurfaceVariantColor}" Padding="16,16,16,16">
				      <StackPanel Orientation="Vertical" Spacing="12" CounterAxisAlignment="Stretch">
				        <TextBlock Text="Actions" Style="{StaticResource MaterialTitleSmall}" />
				        <Button x:Uid="EmptyPage.Rail.NewIssue" Style="{StaticResource MaterialFilledButtonStyle}" Command="{Binding NewIssueCommand}" MinHeight="44">
				          <StackPanel Orientation="Horizontal" Spacing="8"><SymbolIcon Symbol="Add" /><TextBlock Text="New Issue" /></StackPanel>
				        </Button>
				        <Button x:Uid="EmptyPage.Rail.NewPR" Style="{StaticResource MaterialOutlinedButtonStyle}" Command="{Binding NewPRCommand}" MinHeight="44">
				          <StackPanel Orientation="Horizontal" Spacing="8"><SymbolIcon Symbol="Add" /><TextBlock Text="New PR" /></StackPanel>
				        </Button>
				        <Button x:Uid="EmptyPage.Rail.Merge" Style="{StaticResource MaterialFilledButtonStyle}" Command="{Binding MergeCommand}" MinHeight="44">
				          <StackPanel Orientation="Horizontal" Spacing="8"><SymbolIcon Symbol="Accept" /><TextBlock Text="Merge" /></StackPanel>
				        </Button>
				        <Button x:Uid="EmptyPage.Rail.Deploy" Style="{StaticResource MaterialOutlinedButtonStyle}" Command="{Binding DeployCommand}" MinHeight="44">
				          <StackPanel Orientation="Horizontal" Spacing="8"><SymbolIcon Symbol="Upload" /><TextBlock Text="Deploy" /></StackPanel>
				        </Button>
				
				          <StackPanel Orientation="Vertical" Spacing="6">
				            <TextBlock Text="CI Status" Style="{StaticResource MaterialLabelLarge}" />
				            <TextBlock Text="{Binding CI.Status}" Style="{StaticResource MaterialBodyMedium}" />
				            <ProgressBar Value="{Binding CI.Progress}" Maximum="100" Height="6" Style="{StaticResource MaterialProgressBarStyle}" />
				          </StackPanel>
				
				        <TextBlock Text="Filters" Style="{StaticResource MaterialLabelSmall}" />
				        <StackPanel Orientation="Vertical" Spacing="8">
				          <CheckBox Content="Show open only" IsChecked="{Binding Filters.OpenOnly}" />
				          <CheckBox Content="Show PRs" IsChecked="{Binding Filters.IncludePRs}" />
				        </StackPanel>
				      </StackPanel>
				    </Border>
				
				    <Grid Grid.Row="2" Grid.ColumnSpan="2" Background="{StaticResource SurfaceColor}" Padding="16,16,16,16">
				      <TextBlock Text="{Binding Repo.Footnote}" Style="{StaticResource MaterialCaptionSmall}" VerticalAlignment="Center" />
				    </Grid>
				  </Grid>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind } } }.AddGeneratedSources();

		test.ExpectedDiagnostics.AddRange(
		[
			DiagnosticResult.CompilerError("UXAML0001").WithSpan("//Project/0/MainPage.xaml", 40, 14, 40, 14).WithArguments("Property 'CounterAxisAlignment' does not exist on 'StackPanel'"),
			DiagnosticResult.CompilerError("UXAML0001").WithSpan("//Project/0/MainPage.xaml", 40, 14, 40, 14).WithArguments("Property 'Justify' does not exist on 'StackPanel'"),
			DiagnosticResult.CompilerError("UXAML0001").WithSpan("//Project/0/MainPage.xaml", 60, 16, 60, 16).WithArguments("Property 'CounterAxisAlignment' does not exist on 'StackPanel'"),
			DiagnosticResult.CompilerError("UXAML0001").WithSpan("//Project/0/MainPage.xaml", 107, 8, 107, 8).WithArguments("Property 'CounterAxisAlignment' does not exist on 'StackPanel'"),
			DiagnosticResult.CompilerError("UXAML0001").WithSpan("//Project/0/MainPage.xaml", 92, 37, 92, 37).WithArguments("Missing comma between members of 'Binding'"),
			DiagnosticResult.CompilerError("UXAML0001").WithSpan("//Project/0/MainPage.xaml", 92, 22, 92, 22).WithArguments("Property 'AncestorType' is not supported on 'RelativeSource'"),
			DiagnosticResult.CompilerError("UXAML0001").WithSpan("//Project/0/MainPage.xaml", 95, 36, 95, 36).WithArguments("Missing comma between members of 'Binding'"),
			DiagnosticResult.CompilerError("UXAML0001").WithSpan("//Project/0/MainPage.xaml", 95, 22, 95, 22).WithArguments("Property 'AncestorType' is not supported on 'RelativeSource'"),
		]);

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_InvalidXaml_Case001_BindingError()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page
					x:Class="TestRepro.MainPage"
					xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
					xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006">

					<TextBlock Text="{Binding ThePath RelativeSource={RelativeSource TemplatedParent}}" />
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind } } }.AddGeneratedSources();

		test.ExpectedDiagnostics.AddRange(
		[
			DiagnosticResult.CompilerError("UXAML0001").WithSpan("//Project/0/MainPage.xaml", 7, 10, 7, 10).WithArguments("Missing comma between members of 'Binding'"),
		]);

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_InvalidXaml_Case001_InvalidResourceSourceProperty()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page
					x:Class="TestRepro.MainPage"
					xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
					xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006">

					<TextBlock Text="{Binding ThePath, RelativeSource={RelativeSource AncestorType=Page}}" />
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind } } }.AddGeneratedSources();

		test.ExpectedDiagnostics.AddRange(
		[
			DiagnosticResult.CompilerError("UXAML0001").WithSpan("//Project/0/MainPage.xaml", 7, 3, 7, 3).WithArguments("Property 'AncestorType' is not supported on 'RelativeSource'"),
		]);

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_InvalidXaml_Case001_InvalidResourceSourceMode()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page
					x:Class="TestRepro.MainPage"
					xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
					xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006">

					<TextBlock Text="{Binding ThePath, RelativeSource={RelativeSource Mode=Page}}" />
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind } } }.AddGeneratedSources();

		test.ExpectedDiagnostics.AddRange(
		[
			DiagnosticResult.CompilerError("UXAML0001").WithSpan("//Project/0/MainPage.xaml", 7, 3, 7, 3).WithArguments("'Page' is not a valid 'RelativeSourceMode'"),
		]);

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_InvalidXaml_InvalidEnumValue()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page
					x:Class="TestRepro.MainPage"
					xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">

					<StackPanel Orientation="InvalidOrientation">
						<TextBlock Text="Hello" />
					</StackPanel>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles)
		{
			TestState = { Sources = { _emptyCodeBehind } },
			TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck,
		};

		test.ExpectedDiagnostics.AddRange(
		[
			DiagnosticResult.CompilerError("UXAML0001").WithSpan("//Project/0/MainPage.xaml", 6, 3, 6, 3).WithArguments("Failed to create a 'Microsoft.UI.Xaml.Controls.Orientation' from the text 'InvalidOrientation'"),
		]);

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_InvalidXaml_MultipleInvalidEnumValues()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page
					x:Class="TestRepro.MainPage"
					xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">

					<StackPanel Orientation="BadValue">
						<TextBlock TextWrapping="BadWrap" Text="Hello" />
					</StackPanel>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles)
		{
			TestState = { Sources = { _emptyCodeBehind } },
			TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck,
		};

		test.ExpectedDiagnostics.AddRange(
		[
			DiagnosticResult.CompilerError("UXAML0001").WithSpan("//Project/0/MainPage.xaml", 6, 3, 6, 3).WithArguments("Failed to create a 'Microsoft.UI.Xaml.Controls.Orientation' from the text 'BadValue'"),
			DiagnosticResult.CompilerError("UXAML0001").WithSpan("//Project/0/MainPage.xaml", 7, 4, 7, 4).WithArguments("Failed to create a 'Microsoft.UI.Xaml.TextWrapping' from the text 'BadWrap'"),
		]);

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_InvalidXaml_Case002()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page x:Class="TestRepro.MainPage" Background="{StaticResource BackgroundColor}" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:sys="using:System">
				
				  	<Grid Margin="16,16,16,16">
				<Grid Grid.Row="0">
				<Image HorizontalAlignment="Left" VerticalAlignment="Center" Height="40" Width="40" Source="ms-appx:///Assets/Icons/iconLogo.targetsize-32.png" Grid.Column="0" x:Uid="MainPage.Image.Logo" />
				    <TextBlock Text="Activités GitHub" Style="{StaticResource TitleTextBlockStyle}" VerticalAlignment="Center" Grid.Column="1" x:Uid="MainPage.Label.Title" />
				    <StackPanel HorizontalAlignment="Right" VerticalAlignment="Center" Orientation="Horizontal" Grid.Column="2">
				    <Button Margin="0,0,8,0" Style="{StaticResource DefaultButtonStyle}" Command="{Binding SyncCommand}" Content="Sync" x:Uid="MainPage.Button.Sync" />
				        <Button Style="{StaticResource AccentButtonStyle}" Command="{Binding PushToBambooCommand}" Content="Push sélection" x:Uid="MainPage.Button.Push" />
				    </StackPanel>
				    <Grid.ColumnDefinitions>
				    <ColumnDefinition Width="56" />
				    <ColumnDefinition Width="*" />
				        <ColumnDefinition Width="Auto" />
				    </Grid.ColumnDefinitions>
				</Grid>
				<Grid Margin="0,12,0,0" Grid.Row="1">
				<ListView ItemContainerStyle="{StaticResource DefaultListViewItemStyle}" SelectedItem="{Binding SelectedActivity}" ItemsSource="{Binding Activities}" Grid.Column="0" x:Uid="MainPage.List.Activities" x:Name="ActivitiesList">
				<ListView.ItemTemplate><DataTemplate>
				    <Border BorderThickness="1,1,1,1" Margin="0,6,0,6" Padding="12,12,12,12" CornerRadius="8,8,8,8">
				    <Grid>
				        <Border VerticalAlignment="Top" CornerRadius="20,20,20,20" Height="40" Width="40">
				        <Image HorizontalAlignment="Center" VerticalAlignment="Center" Stretch="Uniform" Source="{Binding SourceIconPath}" /></Border>
				        <StackPanel Margin="12,0,12,0" Grid.Column="1">
				        <StackPanel Orientation="Horizontal">
				        <TextBlock Style="{StaticResource BodyStrongTextBlockStyle}">
				        <Run Text="{Binding RepoName}" />
				            <Run Text=" · " />
				            <Run Text="{Binding Type}" />
				        </TextBlock>
				        </StackPanel>
				        <TextBlock Margin="0,6,0,0" TextWrapping="Wrap" Text="{Binding Title}" Style="{StaticResource BodyTextBlockStyle}" />
				            <TextBlock Margin="0,6,0,0" TextWrapping="Wrap" Text="{Binding Description}" Style="{StaticResource CaptionTextBlockStyle}" />
				        </StackPanel>
				        <StackPanel VerticalAlignment="Top" HorizontalAlignment="Right" Grid.Column="2">
				        <TextBlock HorizontalAlignment="Right" Text="{Binding Timestamp}" Style="{StaticResource CaptionTextBlockStyle}" />
				            <StackPanel HorizontalAlignment="Right" Margin="0,8,0,0" Orientation="Horizontal">
				            <NumberBox SmallChange="5" Minimum="0" Value="{Binding DurationMinutes}" Width="72" x:Uid="MainPage.NumberBox.Duration" />
				                <Button Margin="8,0,0,0" Style="{StaticResource DefaultButtonStyle}" CommandParameter="{Binding}" Command="{Binding EditDurationCommand ElementName=ActivitiesList}" Content="Edit" />
				            </StackPanel>
				            <StackPanel HorizontalAlignment="Right" Margin="0,8,0,0" Orientation="Horizontal">
				                <CheckBox Content="Exporter" IsChecked="{Binding MarkForExport}" x:Uid="MainPage.Check.Export" />
				            </StackPanel>
				        </StackPanel>
				        <Grid.ColumnDefinitions>
				        <ColumnDefinition Width="48" />
				        <ColumnDefinition Width="*" />
				            <ColumnDefinition Width="120" />
				        </Grid.ColumnDefinitions>
				    </Grid>
				    <Border.Shadow><ThemeShadow /></Border.Shadow>
				    </Border>
				</DataTemplate></ListView.ItemTemplate>
				</ListView>
				<Border Visibility="Collapsed" Margin="12,0,0,0" Padding="12,12,12,12" Grid.Column="1" x:Name="DetailPanel">
				<StackPanel>
				<TextBlock Text="{Binding SelectedActivity.Title}" Style="{StaticResource TitleTextBlockStyle}" x:Uid="MainPage.Detail.Title" />
				    <TextBlock Margin="0,8,0,0" TextWrapping="Wrap" Text="{Binding SelectedActivity.Description}" Style="{StaticResource BodyTextBlockStyle}" />
				    <TextBlock Margin="0,12,0,0" Text="Durée" Style="{StaticResource CaptionTextBlockStyle}" />
				    <NumberBox SmallChange="5" Minimum="0" Value="{Binding SelectedActivity.DurationMinutes}" x:Uid="MainPage.Detail.Duration" />
				    <StackPanel Margin="0,16,0,0" Orientation="Horizontal">
				    <Button Style="{StaticResource AccentButtonStyle}" CommandParameter="{Binding SelectedActivity}" Command="{Binding ApproveCommand}" Content="Approuver" x:Uid="MainPage.Detail.Button.Approve" />
				        <Button Margin="8,0,0,0" Style="{StaticResource DefaultButtonStyle}" CommandParameter="{Binding SelectedActivity}" Command="{Binding SkipCommand}" Content="Ignorer" x:Uid="MainPage.Detail.Button.Skip" />
				    </StackPanel>
				</StackPanel>
				</Border>
				<Grid.ColumnDefinitions>
				<ColumnDefinition Width="2*" />
				    <ColumnDefinition x:Name="PreviewColumn" Width="0" MinWidth="280" MaxWidth="420" />
				</Grid.ColumnDefinitions>
				</Grid>
				<StackPanel Margin="0,12,0,0" HorizontalAlignment="Center" Orientation="Horizontal" Grid.Row="1">
				    <Button Style="{StaticResource DefaultButtonStyle}" Command="{Binding LoadMoreCommand}" Content="Charger plus" x:Uid="MainPage.Button.LoadMore" />
				</StackPanel>
				<Grid.RowDefinitions>
				<RowDefinition Height="56" />
				    <RowDefinition Height="*" />
				</Grid.RowDefinitions>
				</Grid>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind } } }.AddGeneratedSources();

		test.ExpectedDiagnostics.AddRange(
		[
			DiagnosticResult.CompilerError("UXAML0001").WithSpan("//Project/0/MainPage.xaml", 39, 37, 39, 37).WithArguments("Missing comma between members of 'Binding'"),
		]);

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_InvalidXaml_Case003()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page x:Class="TestRepro.MainPage" Background="{StaticResource BackgroundColor}" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:sys="using:System">
				
				 
				  <Grid Padding="16,16,16,16" RowSpacing="0">
				    <Grid.RowDefinitions>
				      <RowDefinition Height="56" />
				      <RowDefinition Height="*" />
				    </Grid.RowDefinitions>
				
				    <Border Grid.Row="0" VerticalAlignment="Center" Background="{StaticResource SurfaceColor}" CornerRadius="4,4,4,4" Padding="12,12,12,12">
				      <Grid>
				        <TextBlock x:Uid="MainPage.Header.Title" Text="Découvrir" Style="{StaticResource TitleLargeTextBlockStyle}" />
				      </Grid>
				    </Border>
				
				    <Grid Grid.Row="1" ColumnSpacing="16">
				      <Grid.ColumnDefinitions>
				        <ColumnDefinition Width="2*" MinWidth="320" />
				        <ColumnDefinition Width="*" MinWidth="280" />
				      </Grid.ColumnDefinitions>
				
				      <Border Grid.Column="0" Background="{StaticResource SurfaceColor}" CornerRadius="8,8,8,8" Padding="12,12,12,12" BorderBrush="{StaticResource OutlineColor}" BorderThickness="1,1,1,1" Margin="0,0,0,0">
				        <Grid>
				          <Grid.RowDefinitions>
				            <RowDefinition Height="Auto" />
				            <RowDefinition Height="*" />
				          </Grid.RowDefinitions>
				
				          <StackPanel Orientation="Horizontal" Margin="0,0,0,12" VerticalAlignment="Center">
				            <TextBlock x:Uid="MainPage.Ideas.Header" Text="Idées de voyage" Style="{StaticResource TitleTextBlockStyle}" />
				          </StackPanel>
				
				          <ListView Grid.Row="1" ItemsSource="{Binding TravelIdeas}" ItemContainerStyle="{StaticResource DefaultListViewItemStyle}" HorizontalAlignment="Stretch" VerticalAlignment="Stretch">
				            <ListView.ItemTemplate>
				              <DataTemplate>
				                <Border Background="{StaticResource SurfaceVariantColor}" CornerRadius="8,8,8,8" Padding="12,12,12,12" Margin="0,0,0,12" BorderBrush="{StaticResource OutlineVariantColor}" BorderThickness="1,1,1,1">
				                  <Border.Shadow>
				                    <ThemeShadow />
				                  </Border.Shadow>
				                  <Grid>
				                    <Grid.ColumnDefinitions>
				                      <ColumnDefinition Width="Auto" />
				                      <ColumnDefinition Width="*" />
				                    </Grid.ColumnDefinitions>
				
				                    <Image Grid.Column="0" Width="72" Height="72" Source="{Binding imageUri}" Stretch="UniformToFill" Margin="0,0,12,0" />
				
				                    <StackPanel Grid.Column="1" VerticalAlignment="Center">
				                      <TextBlock Text="{Binding title}" Style="{StaticResource SubtitleTextBlockStyle}" TextWrapping="Wrap" />
				                      <TextBlock Text="{Binding description}" Style="{StaticResource BodyTextBlockStyle}" TextWrapping="Wrap" Margin="0,6,0,0" />
				                      <StackPanel Orientation="Horizontal" Margin="0,8,0,0">
				                        <Button x:Uid="MainPage.Ideas.Item.Explore" Content="Explorer" Style="{StaticResource AccentButtonStyle}" HorizontalAlignment="Left" AutomationProperties.Name="Explore idea" />
				                      </StackPanel>
				                    </StackPanel>
				                  </Grid>
				                </Border>
				              </DataTemplate>
				            </ListView.ItemTemplate>
				          </ListView>
				        </Grid>
				      </Border>
				
				      <Border Grid.Column="1" Background="{StaticResource SurfaceColor}" CornerRadius="8,8,8,8" Padding="12,12,12,12" BorderBrush="{StaticResource OutlineColor}" BorderThickness="1,1,1,1">
				        <Grid>
				          <Grid.RowDefinitions>
				            <RowDefinition Height="Auto" />
				            <RowDefinition Height="*" />
				          </Grid.RowDefinitions>
				
				          <TextBlock x:Uid="MainPage.Saved.Header" Text="Lieux sauvegardés" Style="{StaticResource TitleTextBlockStyle}" Margin="0,0,0,12" />
				
				          <ListView Grid.Row="1" ItemsSource="{Binding SavedPlaces}" ItemContainerStyle="{StaticResource DefaultListViewItemStyle}" HorizontalAlignment="Stretch" VerticalAlignment="Stretch">
				            <ListView.ItemTemplate>
				              <DataTemplate>
				                <Border Background="{StaticResource SurfaceVariantColor}" CornerRadius="6,6,6,6" Padding="8,8,8,8" Margin="0,0,0,12" BorderBrush="{StaticResource OutlineVariantColor}" BorderThickness="1,1,1,1">
				                  <Grid>
				                    <Grid.ColumnDefinitions>
				                      <ColumnDefinition Width="56" />
				                      <ColumnDefinition Width="*" />
				                      <ColumnDefinition Width="Auto" />
				                    </Grid.ColumnDefinitions>
				
				                    <Image Grid.Column="0" Width="48" Height="48" Source="{Binding imageUri}" Stretch="Uniform" VerticalAlignment="Center" HorizontalAlignment="Center" />
				
				                    <StackPanel Grid.Column="1" Margin="12,0,12,0" VerticalAlignment="Center">
				                      <TextBlock Text="{Binding name}" Style="{StaticResource BodyStrongTextBlockStyle}" TextWrapping="Wrap" />
				                      <TextBlock Text="{Binding location}" Style="{StaticResource CaptionTextBlockStyle}" TextWrapping="Wrap" Margin="0,4,0,0" />
				                    </StackPanel>
				
				                    <Button x:Uid="MainPage.Saved.Item.Remove" Grid.Column="2" Content="Supprimer" Margin="0,0,0,0" Padding="8,4,8,4" HorizontalAlignment="Right" VerticalAlignment="Center" AutomationProperties.Name="Remove saved place" Background="{StaticResource ErrorContainerColor}" Foreground="{StaticResource OnErrorContainerColor}" />
				                  </Grid>
				                </Border>
				              </DataTemplate>
				            </ListView.ItemTemplate>
				          </ListView>
				        </Grid>
				      </Border>
				    </Grid>
				  </Grid>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind } } }.AddGeneratedSources();

		test.ExpectedDiagnostics.AddRange(
		[
		]);

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_WMC0907_xNameless_xLoad()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml", MainPageXamlBoilerplate("""
				<TextBlock x:Load="False" />
			""")),
		};

		var test = new Verify.Test(xamlFiles)
			.AddSource(_emptyCodeBehind)
			.AddGeneratedSources();

		test.ExpectedDiagnostics.AddRange(
		[
			DiagnosticResult.CompilerError("UXAML0001")
				.WithSpan("//Project/0/MainPage.xaml", 4, 3, 4, 3)
				.WithArguments("Element must have x:Name attribute specified since it uses x:Load."),
		]);

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_WMC0913_xLoad_Root_Element()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml", """
				<Page
					x:Class="TestRepro.MainPage"
					xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
					
					x:Load="False" />
			"""),
		};

		var test = new Verify.Test(xamlFiles)
			.AddSource(_emptyCodeBehind)
			.AddGeneratedSources();

		test.ExpectedDiagnostics.AddRange(
		[
			DiagnosticResult.CompilerError("UXAML0001")
				.WithSpan("//Project/0/MainPage.xaml", 1, 3, 1, 3)
				.WithArguments("x:Load cannot be used on the root of a Page, User Control or DataTemplate, or direct children of a Resource Dictionary, and can only be used on elements of type UIElement or FlyoutBase"),
		]);

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_WMC0913_xLoad_DataTemplate_Root()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml", MainPageXamlBoilerplate("""
				<ContentControl>
					<ContentControl.ContentTemplate>
						<DataTemplate>
							<Border x:Name="RootBorder" x:Load="False" />
						</DataTemplate>
					</ContentControl.ContentTemplate>
				</ContentControl>
			""")),
		};

		var test = new Verify.Test(xamlFiles)
			.AddSource(_emptyCodeBehind)
			.AddGeneratedSources();

		test.ExpectedDiagnostics.AddRange(
		[
			DiagnosticResult.CompilerError("UXAML0001")

				.WithSpan("//Project/0/MainPage.xaml", 7, 6, 7, 6)
				.WithArguments("x:Load cannot be used on the root of a Page, User Control or DataTemplate, or direct children of a Resource Dictionary, and can only be used on elements of type UIElement or FlyoutBase"),
		]);

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_WMC0913_xLoad_ExplicitResDict_Root()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MyRD.xaml","""
				<ResourceDictionary
					xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">

					<Border x:Key="MyKey" x:Name="MyName" x:Load="False" />

				</ResourceDictionary>
			"""),
		};

		var test = new Verify.Test(xamlFiles)
			// no code-behind here for .AddSource()
			.AddGeneratedSources();

		test.ExpectedDiagnostics.AddRange(
		[
			DiagnosticResult.CompilerError("UXAML0001")
				.WithSpan("//Project/0/MyRD.xaml", 5, 4, 5, 4)
				.WithArguments("x:Load cannot be used on the root of a Page, User Control or DataTemplate, or direct children of a Resource Dictionary, and can only be used on elements of type UIElement or FlyoutBase"),
		]);

		await test.RunAsync();
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25221")]
	public async Task When_Conditional_Prefixes_Set_The_Same_Member()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page x:Class="TestRepro.MainPage"
				      xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
				      xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
				      xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
				      xmlns:not_win="http://uno.ui/not_win"
				      xmlns:desktop="http://uno.ui/desktop"
				      mc:Ignorable="desktop">
				  <Button not_win:IsEnabled="True" desktop:IsEnabled="False" />
				</Page>
				"""),
		};

		var test = new Verify.Test(xamlFiles)
			.AddSource(_emptyCodeBehind)
			.AddGeneratedSources();
		test.TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck;
		test.GlobalConfigOverride = new()
		{
			["build_property.IncludeXamlNamespacesProperty"] = "not_win,desktop",
		};

		test.ExpectedDiagnostics.Add(
			DiagnosticResult.CompilerError("UXAML0001")
				.WithSpan("//Project/0/MainPage.xaml", 8, 36, 8, 36)
				.WithArguments("The property 'IsEnabled' is set more than once (by 'not_win:IsEnabled' and 'desktop:IsEnabled'). [Line: 8 Position: 36]"));

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_WMC0913_xLoad_ImplicitResDict_Root()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml", MainPageXamlBoilerplate("""
				<Page.Resources>
					<Border x:Key="MyKey" x:Name="MyName" x:Load="False" />
				</Page.Resources>
			""")),
		};

		var test = new Verify.Test(xamlFiles)
			.AddSource(_emptyCodeBehind)
			.AddGeneratedSources();

		test.ExpectedDiagnostics.AddRange(
		[
			DiagnosticResult.CompilerError("UXAML0001")
				.WithSpan("//Project/0/MainPage.xaml", 5, 4, 5, 4)
				.WithArguments("x:Load cannot be used on the root of a Page, User Control or DataTemplate, or direct children of a Resource Dictionary, and can only be used on elements of type UIElement or FlyoutBase"),
		]);

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_WMC0913_xLoad_DataTemplate_NestedMember_OK()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml", MainPageXamlBoilerplate("""
				<Page.Resources>
					<DataTemplate>
						<Border>
							<Border x:Name="RootBorder" x:Load="False" />
						</Border>
					</DataTemplate>
				</Page.Resources>
			""")),
		};

		var test = new Verify.Test(xamlFiles)
			.AddSource(_emptyCodeBehind)
			.AddGeneratedSources();

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_WMC0913_xLoad_ResDict_NestedMember_OK()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml", MainPageXamlBoilerplate("""
				<Page.Resources>
					<Button x:Key="TestButtonResource">
						<Border x:Name="NestedMember" x:Load="False" />
					</Button>
				</Page.Resources>
			""")),
		};

		var test = new Verify.Test(xamlFiles)
			.AddSource(_emptyCodeBehind)
			.AddGeneratedSources();

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_Binding_On_Unresolved_Attached_Property_Owner()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page
					x:Class="TestRepro.MainPage"
					xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
					xmlns:u="using:Does.Not.Exist">

					<StackPanel>
						<ListView u:ListViewBaseCommand.Command="{Binding ItemCommand}" />
						<Button u:Missing.Value="{Binding Tag}" />
					</StackPanel>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles)
		{
			TestState = { Sources = { _emptyCodeBehind } },
			TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck,
		};

		test.ExpectedDiagnostics.AddRange(
		[
			DiagnosticResult.CompilerError("UXAML0001").WithSpan("//Project/0/MainPage.xaml", 8, 4, 8, 4).WithArguments("Property 'ListViewBaseCommand.Command' cannot be bound: the type 'ListViewBaseCommand' could not be found in 'using:Does.Not.Exist'"),
			DiagnosticResult.CompilerError("UXAML0001").WithSpan("//Project/0/MainPage.xaml", 9, 4, 9, 4).WithArguments("Property 'Missing.Value' cannot be bound: the type 'Missing' could not be found in 'using:Does.Not.Exist'"),
		]);

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_Binding_On_Resolved_Or_Ignorable_Attached_Property_OK()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page
					x:Class="TestRepro.MainPage"
					xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
					xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
					xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
					mc:Ignorable="d">

					<Grid>
						<ListView
							Grid.Row="{Binding Row}"
							ToolTipService.ToolTip="{Binding Tip}"
							d:DesignItems="{Binding Samples}" />
					</Grid>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles)
		{
			TestState = { Sources = { _emptyCodeBehind } },
			TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck,
		};

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_DuplicateProperty_AttributeAndImplicitContent()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page x:Class="TestRepro.MainPage"
					  xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
					<ContentControl Content="Hello">
						<TextBlock Text="World" />
					</ContentControl>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind } } }.AddGeneratedSources();

		test.ExpectedDiagnostics.Add(
			DiagnosticResult.CompilerError("XLS0501").WithSpan("//Project/0/MainPage.xaml", 5, 4, 5, 4).WithArguments("The property 'Content' is set more than once"));

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_DuplicateProperty_AttributeAndPropertyElement()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page x:Class="TestRepro.MainPage"
					  xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
					<ContentControl Content="Hello">
						<ContentControl.Content>
							<TextBlock Text="World" />
						</ContentControl.Content>
					</ContentControl>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind } } }.AddGeneratedSources();

		test.ExpectedDiagnostics.Add(
			DiagnosticResult.CompilerError("XLS0501").WithSpan("//Project/0/MainPage.xaml", 5, 27, 5, 27).WithArguments("The property 'Content' is set more than once"));

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_DuplicateProperty_TwoPropertyElements()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page x:Class="TestRepro.MainPage"
					  xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
					<ContentControl>
						<ContentControl.Content>
							<TextBlock Text="One" />
						</ContentControl.Content>
						<ContentControl.Content>
							<TextBlock Text="Two" />
						</ContentControl.Content>
					</ContentControl>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind } } }.AddGeneratedSources();

		test.ExpectedDiagnostics.Add(
			DiagnosticResult.CompilerError("XLS0501").WithSpan("//Project/0/MainPage.xaml", 8, 27, 8, 27).WithArguments("The property 'Content' is set more than once"));

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_DuplicateProperty_NonContentProperty_AttributeAndPropertyElement()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page x:Class="TestRepro.MainPage"
					  xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
					<TextBlock Text="Hello">
						<TextBlock.Text>World</TextBlock.Text>
					</TextBlock>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind } } }.AddGeneratedSources();

		test.ExpectedDiagnostics.Add(
			DiagnosticResult.CompilerError("XLS0501").WithSpan("//Project/0/MainPage.xaml", 5, 19, 5, 19).WithArguments("The property 'Text' is set more than once"));

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_TextBlock_TextAttribute_AndLiteralContent_NoDuplicate()
	{
		// WinUI maps the [ContentProperty] of TextBlock to Inlines: the Text="..." attribute and the
		// literal text content target two different XamlProperties (Text vs Inlines) so the parser
		// does NOT raise a duplicate-property error. WinUI accepts this and renders the concatenated
		// content (e.g., <TextBlock Text="Hi"> dsaf</TextBlock> renders as "Hidsaf").
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page x:Class="TestRepro.MainPage"
					  xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
					<TextBlock Text="Hi">Something</TextBlock>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind } } }.AddGeneratedSources();

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_TextBlock_TextAttribute_AndNestedRuns_NoDuplicate()
	{
		// Same as above with explicit Run children — Inlines collection vs Text property, no duplicate.
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page x:Class="TestRepro.MainPage"
					  xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
					<TextBlock Text="Hi">
						<Run Text="A" />
						<Run Text="B" />
					</TextBlock>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind } } }.AddGeneratedSources();

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_DuplicateProperty_DatePickerHeaderAttributeAndImplicitContent()
	{
		// DatePicker has [ContentProperty(Name = nameof(Header))], so Header attribute and implicit
		// child content target the same property — must throw "set more than once".
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page x:Class="TestRepro.MainPage"
					  xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
					<DatePicker Header="Test">
						Test
					</DatePicker>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind } } }.AddGeneratedSources();

		test.ExpectedDiagnostics.Add(
			DiagnosticResult.CompilerError("XLS0501").WithSpan("//Project/0/MainPage.xaml", 4, 28, 4, 28).WithArguments("The property 'Header' is set more than once"));

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_DatePickerHeaderAttribute_AndOnlyWhitespaceContent_NoDuplicate()
	{
		// Whitespace-only content between an opening and closing tag is not a real property
		// assignment and must NOT trigger the duplicate detector.
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page x:Class="TestRepro.MainPage"
					  xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
					<DatePicker Header="Test">

					</DatePicker>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind } } }.AddGeneratedSources();

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_DuplicateProperty_NonContentProperty_TwoPropertyElements()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page x:Class="TestRepro.MainPage"
					  xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
					<TextBlock>
						<TextBlock.Text>One</TextBlock.Text>
						<TextBlock.Text>Two</TextBlock.Text>
					</TextBlock>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind } } }.AddGeneratedSources();

		test.ExpectedDiagnostics.Add(
			DiagnosticResult.CompilerError("XLS0501").WithSpan("//Project/0/MainPage.xaml", 6, 19, 6, 19).WithArguments("The property 'Text' is set more than once"));

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_DuplicateProperty_AttachedProperty_AttributeAndPropertyElement()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page x:Class="TestRepro.MainPage"
					  xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
					  xmlns:local="using:TestRepro">
					<Grid>
						<Button Grid.Row="0">
							<Grid.Row>1</Grid.Row>
						</Button>
					</Grid>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind } } }.AddGeneratedSources();

		test.ExpectedDiagnostics.Add(
			DiagnosticResult.CompilerError("XLS0501").WithSpan("//Project/0/MainPage.xaml", 7, 14, 7, 14).WithArguments("The property 'Grid.Row' is set more than once"));

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_DuplicateProperty_AttachedProperty_TwoPropertyElements()
	{
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page x:Class="TestRepro.MainPage"
					  xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
					  xmlns:local="using:TestRepro">
					<Grid>
						<Button>
							<ToolTipService.ToolTip>One</ToolTipService.ToolTip>
							<ToolTipService.ToolTip>Two</ToolTipService.ToolTip>
						</Button>
					</Grid>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind } } }.AddGeneratedSources();

		test.ExpectedDiagnostics.Add(
			DiagnosticResult.CompilerError("XLS0501").WithSpan("//Project/0/MainPage.xaml", 8, 28, 8, 28).WithArguments("The property 'ToolTipService.ToolTip' is set more than once"));

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_DuplicateProperty_ImplicitContentAroundPropertyElement()
	{
		// Like WinUI, a property element ends the implicit content, so what follows sets Children again.
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page x:Class="TestRepro.MainPage"
					  xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
					  xmlns:local="using:TestRepro">
					<StackPanel>
						<TextBlock Text="One" />
						<StackPanel.Tag>Tag</StackPanel.Tag>
						<TextBlock Text="Two" />
					</StackPanel>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind } } }.AddGeneratedSources();

		test.ExpectedDiagnostics.Add(
			DiagnosticResult.CompilerError("XLS0501").WithSpan("//Project/0/MainPage.xaml", 8, 4, 8, 4).WithArguments("The property 'Children' is set more than once"));

		await test.RunAsync();
	}

	[TestMethod]
	public async Task When_SameNamedProperties_OfDifferentOwners_NoDuplicate()
	{
		// Extensions.Content is an attached property, unrelated to Button.Content.
		var xamlFiles = new[]
		{
			new XamlFile("MainPage.xaml",
				"""
				<Page x:Class="TestRepro.MainPage"
					  xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
					  xmlns:local="using:TestRepro">
					<StackPanel>
						<Button Content="Hello" AutomationProperties.Name="Automation" Name="MyButton">
							<local:Extensions.Content>
								<TextBlock Text="World" />
							</local:Extensions.Content>
						</Button>
					</StackPanel>
				</Page>

				"""),
		};

		var test = new Verify.Test(xamlFiles) { TestState = { Sources = { _emptyCodeBehind, """
			namespace TestRepro;

			public static class Extensions
			{
				public static object GetContent(Microsoft.UI.Xaml.DependencyObject target) => null;

				public static void SetContent(Microsoft.UI.Xaml.DependencyObject target, object value) { }
			}
			""" } } }.AddGeneratedSources();

		await test.RunAsync();
	}
}
