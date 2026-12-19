using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Testing;
using Uno.UI.SourceGenerators.BindableTypeProviders;
using Uno.UI.SourceGenerators.Tests.Verifiers;

namespace Uno.UI.SourceGenerators.Tests.BindableTypeProvidersTests;

[TestClass]
public class Given_BindableTypeProvidersSourceGenerator
{
	// The provider switches from a switch/case lookup to a dictionary at 1000 non-generic bindable types.
	private const int DictionaryModeTypeCount = 1000;

	private const string GlobalConfig = """
		is_global = true
		build_property.MSBuildProjectFullPath = //Project/0/Project.csproj
		build_property.RootNamespace = MyProject
		build_property.AssemblyName = MyProject
		build_property.IntermediateOutputPath = obj/
		build_property.IsUnoHead = true
		""";

	[TestMethod]
	[DataRow(1, DisplayName = "Switch mode")]
	[DataRow(DictionaryModeTypeCount, DisplayName = "Dictionary mode")]
	public async Task When_KnownMissingTypes_Disabled_In_Debug(int typeCount)
	{
		// The generated provider must compile once _knownMissingTypes is compiled out.
		await CreateTest(typeCount, "DEBUG", "UNO_DISABLE_KNOWN_MISSING_TYPES").RunAsync();
	}

	[TestMethod]
	[DataRow(1, DisplayName = "Switch mode")]
	[DataRow(DictionaryModeTypeCount, DisplayName = "Dictionary mode")]
	public async Task When_KnownMissingTypes_Reported_In_Debug(int typeCount)
	{
		var test = CreateTest(typeCount, "DEBUG");

		await test.RunAsync();

		test.GeneratedCode.Should().Contain("_knownMissingTypes");
		test.GeneratedCode.Should().Contain("""$"The Bindable attribute is missing and the type [{type.FullName}] is not known by the MetadataProvider.""");
	}

	[TestMethod]
	public async Task When_Provider_Generated_Then_Hidden_From_IntelliSense()
	{
		var test = CreateTest(1);

		await test.RunAsync();

		test.GeneratedCode.Should().MatchRegex(@"EditorBrowsable\(global::System\.ComponentModel\.EditorBrowsableState\.Never\)\]\s+public class BindableMetadataProvider\b");
	}

	[TestMethod]
	public async Task When_DependencyProperty_Then_Property_Type_Is_Named_For_Trimming()
	{
		// The metadata names the type of each dependency property, the only place a trimmed app learns
		// that a binding path may continue into its members.
		var test = CreateTest("""
			using Microsoft.UI.Xaml;

			namespace MyProject;

			public class Payload
			{
				public string Name { get; set; }
			}

			public enum Mode { Off, On }

			[Microsoft.UI.Xaml.Data.Bindable]
			public class Owner : DependencyObject
			{
				public static readonly DependencyProperty PayloadProperty = DependencyProperty.Register("Payload", typeof(Payload), typeof(Owner), null);

				public Payload Payload
				{
					get => (Payload)GetValue(PayloadProperty);
					set => SetValue(PayloadProperty, value);
				}

				public static readonly DependencyProperty ModeProperty = DependencyProperty.RegisterAttached("Mode", typeof(Mode), typeof(Owner), null);

				public static Mode GetMode(DependencyObject target) => (Mode)target.GetValue(ModeProperty);

				public static void SetMode(DependencyObject target, Mode value) => target.SetValue(ModeProperty, value);

				public static readonly DependencyProperty DataProperty = DependencyProperty.RegisterAttached("Data", typeof(object), typeof(Owner), null);

				public static dynamic GetData(DependencyObject target) => target.GetValue(DataProperty);

				public static void SetData(DependencyObject target, dynamic value) => target.SetValue(DataProperty, (object)value);
			}
			""");

		await test.RunAsync();

		test.GeneratedCode.Should().Contain("bindableType.AddProperty(global::MyProject.Owner.PayloadProperty, typeof(global::MyProject.Payload));");
		test.GeneratedCode.Should().Contain("bindableType.AddProperty(global::MyProject.Owner.ModeProperty, typeof(global::MyProject.Mode));");
		test.GeneratedCode.Should().Contain("bindableType.AddProperty(global::MyProject.Owner.DataProperty);");
	}

	[TestMethod]
	public async Task When_Constructor_Requires_Unreferenced_Code_Then_Activator_Suppresses_IL2026()
	{
		// Metadata is generated for referenced types the app never uses, so the warning isn't actionable.
		var test = CreateTest("""
			using System.Diagnostics.CodeAnalysis;
			using Microsoft.UI.Xaml;

			namespace MyProject;

			[RequiresUnreferencedCode("Not trim-safe.")]
			[Microsoft.UI.Xaml.Data.Bindable]
			public class TypeRequires : DependencyObject { }

			[Microsoft.UI.Xaml.Data.Bindable]
			public class CtorRequires : DependencyObject
			{
				[RequiresUnreferencedCode("Not trim-safe.")]
				public CtorRequires() { }
			}

			[Microsoft.UI.Xaml.Data.Bindable]
			public class TrimSafe : DependencyObject { }
			""");

		await test.RunAsync();

		const string Suppression = """[global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Generated for every referenced bindable type, used or not, and only called for Type-based activation.")]""";
		foreach (var type in new[] { "TypeRequires", "CtorRequires" })
		{
			test.GeneratedCode.Should().MatchRegex($@"{Regex.Escape(Suppression)}\s+private static object CreateInstance\(\) => new global::MyProject\.{Regex.Escape(type)}\(\);");
		}

		test.GeneratedCode.Should().Contain("private static object CreateInstance() => new global::MyProject.TrimSafe();");
		test.GeneratedCode.Should().NotMatchRegex(@"\)\]\s+private static object CreateInstance\(\) => new global::MyProject\.TrimSafe\(\);");
	}

	[TestMethod]
	public async Task When_RequiresUnreferencedCode_Is_Polyfilled_Then_Activator_Suppresses_IL2026()
	{
		// Libraries targeting older frameworks declare their own copy of the attribute; the trim analyzer matches it by name.
		var test = CreateTest("""
			using Microsoft.UI.Xaml;

			namespace System.Diagnostics.CodeAnalysis
			{
				[System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Constructor | System.AttributeTargets.Method)]
				internal sealed class RequiresUnreferencedCodeAttribute(string message) : System.Attribute
				{
					public string Message { get; } = message;
				}
			}

			namespace Other
			{
				[System.AttributeUsage(System.AttributeTargets.Class)]
				internal sealed class RequiresUnreferencedCodeAttribute(string message) : System.Attribute
				{
					public string Message { get; } = message;
				}
			}

			namespace MyProject
			{
				[System.Diagnostics.CodeAnalysis.RequiresUnreferencedCode("Not trim-safe.")]
				[Microsoft.UI.Xaml.Data.Bindable]
				public class PolyfillRequires : DependencyObject { }

				[Other.RequiresUnreferencedCode("Not the trimming attribute.")]
				[Microsoft.UI.Xaml.Data.Bindable]
				public class OtherNamespaceAttribute : DependencyObject { }
			}
			""");

		await test.RunAsync();

		test.GeneratedCode.Should().MatchRegex(@"UnconditionalSuppressMessage\(""Trimming"", ""IL2026""[^\]]*\)\]\s+private static object CreateInstance\(\) => new global::MyProject\.PolyfillRequires\(\);");
		test.GeneratedCode.Should().Contain("private static object CreateInstance() => new global::MyProject.OtherNamespaceAttribute();");
		test.GeneratedCode.Should().NotMatchRegex(@"\)\]\s+private static object CreateInstance\(\) => new global::MyProject\.OtherNamespaceAttribute\(\);");
	}

	[TestMethod]
	public async Task When_GeneratedBindableCustomProperty_Then_Metadata_Generated()
	{
		// CsWinRT's attribute marks a type for trimming-safe '{Binding}' on WinUI, so code shared with WinUI only needs one attribute.
		var test = CreateTest("""
			namespace MyProject;

			[WinRT.GeneratedBindableCustomProperty]
			public partial class Token
			{
				public string DisplayText { get; set; }
			}

			[WinRT.GeneratedBindableCustomProperty(new[] { nameof(Name) }, new global::System.Type[0])]
			public partial class FilteredToken
			{
				public string Name { get; set; }
			}

			public class NotBindable
			{
				public string Ignored { get; set; }
			}
			""");

		await test.RunAsync();

		test.GeneratedCode.Should().Contain("typeof(global::MyProject.Token)");
		test.GeneratedCode.Should().Contain("bindableType.AddProperty(\"DisplayText\"");
		test.GeneratedCode.Should().Contain("typeof(global::MyProject.FilteredToken)");
		test.GeneratedCode.Should().NotContain("typeof(global::MyProject.NotBindable)");
	}

	private static Test CreateTest(int typeCount, params string[] preprocessorSymbols)
		=> CreateTest(GenerateBindableTypes(typeCount), typeCount >= DictionaryModeTypeCount, preprocessorSymbols);

	private static Test CreateTest(string source, bool isDictionaryMode = false, params string[] preprocessorSymbols)
	{
		var test = new Test(preprocessorSymbols, isDictionaryMode)
		{
			ReferenceAssemblies = _Dotnet.Current.ReferenceAssemblies,
			TestBehaviors = TestBehaviors.SkipGeneratedSourcesCheck,
			TestState =
			{
				Sources = { source },
				AnalyzerConfigFiles = { ("/.globalconfig", GlobalConfig) },
			},
		};

		test.TestState.AdditionalReferences.AddRange(UnoAssemblyHelper.LoadAssemblies());

		return test;
	}

	private static string GenerateBindableTypes(int count)
	{
		var builder = new StringBuilder("namespace MyProject;\r\n");
		for (var i = 0; i < count; i++)
		{
			builder.Append($"[Microsoft.UI.Xaml.Data.Bindable] public class BindableType{i:0000} {{ public int Value {{ get; set; }} }}\r\n");
		}

		return builder.ToString();
	}

	private sealed class Test(string[] preprocessorSymbols, bool isDictionaryMode) : CSharpSourceGeneratorVerifier<BindableTypeProvidersSourceGenerator>.Test
	{
		public string GeneratedCode { get; private set; } = "";

		protected override ParseOptions CreateParseOptions()
			=> ((CSharpParseOptions)base.CreateParseOptions()).WithPreprocessorSymbols(preprocessorSymbols);

		protected override async Task<(Compilation compilation, ImmutableArray<Diagnostic> generatorDiagnostics)> GetProjectCompilationAsync(Project project, IVerifier verifier, CancellationToken cancellationToken)
		{
			var result = await base.GetProjectCompilationAsync(project, verifier, cancellationToken);

			GeneratedCode = result.compilation.SyntaxTrees
				.Single(tree => tree.FilePath.EndsWith("BindableMetadata.g.cs", StringComparison.Ordinal))
				.ToString();

			// Make sure the lookup mode under test is the one generated.
			GeneratedCode.Should().Contain(isDictionaryMode ? "_bindableTypeCacheByFullName" : "_bindableTypes[");

			return result;
		}
	}
}
