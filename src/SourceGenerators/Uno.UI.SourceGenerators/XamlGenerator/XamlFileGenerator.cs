#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Uno.Disposables;
using Uno.Extensions;
using Uno.MsBuildTasks.Utils;
using Uno.Roslyn;
using Uno.UI.SourceGenerators.BindableTypeProviders;
using Uno.UI.SourceGenerators.Helpers;
using Uno.UI.SourceGenerators.Utils;
using Uno.UI.SourceGenerators.XamlGenerator.Utils;
using Uno.UI.SourceGenerators.XamlGenerator.XamlRedirection;
using Uno.UI.Xaml;

namespace Uno.UI.SourceGenerators.XamlGenerator
{
	internal partial class XamlFileGenerator
	{
		private const string GlobalPrefix = "global::";
		private const string QualifiedNamespaceMarker = ".";

		private static readonly char[] _dotArray = new[] { '.' };
		private static readonly char[] _parenthesesArray = new[] { '(', ')' };

		private static readonly Dictionary<string, string[]> _knownNamespaces = new Dictionary<string, string[]>
		{
			{
				XamlConstants.PresentationXamlXmlNamespace,
				XamlConstants.Namespaces.PresentationNamespaces
			},
			{
				XamlConstants.XamlXmlNamespace,
				new [] {
					"System",
				}
			},
		};

		private static readonly string[] FrameworkTemplateTypes = new[] { "DataTemplate", "ControlTemplate", "ItemsPanelTemplate" };

		private static readonly XamlType _elementStubXamlType = new XamlType(
			XamlConstants.BaseXamlNamespace,
			"ElementStub",
			new List<XamlType>(),
			new XamlSchemaContext()
		);

		private readonly Dictionary<string, XamlObjectDefinition> _namedResources = new Dictionary<string, XamlObjectDefinition>();
		private readonly List<string> _partials = new List<string>();

		/// <summary>
		/// Names of disambiguated keys associated with resource definitions. These are created for top-level ResourceDictionary declarations only.
		/// </summary>
		private readonly Dictionary<(string? Theme, string ResourceKey), string> _topLevelQualifiedKeys = new Dictionary<(string?, string), string>();
		private readonly Stack<NameScope> _scopeStack = new Stack<NameScope>();
		private readonly Stack<LogicalScope> _logicalScopeStack = new Stack<LogicalScope>();
		private readonly Stack<XLoadScope> _xLoadScopeStack = new Stack<XLoadScope>();
		private int _resourceOwner;
		private int _fieldBackedResourceOwner;
		private readonly XamlFileDefinition _fileDefinition;
		private readonly string _defaultNamespace;
		private readonly RoslynMetadataHelper _metadataHelper;
		private readonly string _fileUniqueId;
		private readonly string[] _analyzerSuppressions;
		private readonly ResourceDetailsCollection _resourceDetailsCollection;
		private int _collectionIndex;
		private int _dictionaryPropertyIndex;
		private int _xBindCounter;
		private string? _themeDictionaryCurrentlyBuilding;
		private readonly XamlGlobalStaticResourcesMap _globalStaticResourcesMap;
		private readonly bool _isUiAutomationMappingEnabled;
		private readonly Dictionary<string, string[]> _uiAutomationMappings;
		private readonly string _defaultLanguage;
		private readonly bool _isHotReloadEnabled;
		private readonly bool _isInsideMainAssembly;
		private readonly bool _isDesignTimeBuild;
		private readonly string _relativePath;
		private string? _fileUri;

		/// <summary>
		/// x:Name cache for the lookups performed in the document.
		/// </summary>
		private Dictionary<string, List<XamlObjectDefinition>> _nameCache = new();

		/// <summary>
		/// True if the file currently being parsed contains a top-level ResourceDictionary definition.
		/// </summary>
		private bool _isTopLevelDictionary;
		private readonly bool _isUnoAssembly;
		private readonly bool _isUnoFluentAssembly;

		private readonly bool _enableFuzzyMatching;

		/// <summary>
		/// True if XAML resource trimming is enabled
		/// </summary>
		private readonly bool _xamlResourcesTrimming;

		/// <summary>
		/// True if the generator is currently creating child subclasses (for templates, etc)
		/// </summary>
		private bool _isInChildSubclass;
		/// <summary>
		/// True if the generator is currently creating the inner singleton class associated with a top-level resource dictionary
		/// </summary>
		private bool _isInSingletonInstance;

		private Stack<INamedTypeSymbol?> _currentStyleTargetTypeStack = new();

		private INamedTypeSymbol? CurrentStyleTargetType
			=> _currentStyleTargetTypeStack.Count > 0 ? _currentStyleTargetTypeStack.Peek() : null;

		/// <summary>
		/// Context to report diagnostics to
		/// </summary>
		private readonly GeneratorExecutionContext _generatorContext;

		/// <summary>
		/// The current DefaultBindMode for x:Bind bindings, as set by app code for the current Xaml subtree.
		/// </summary>
		private readonly Stack<string> _currentDefaultBindMode = new Stack<string>(new[] { "OneTime" });

		private readonly IDictionary<INamedTypeSymbol, XamlType> _xamlTypeToXamlTypeBaseMap;

		private readonly string[] _includeXamlNamespaces;

		private readonly bool _disableBindableTypeProvidersGeneration;
		private readonly bool _enableAlcAppSupport;

		private readonly bool _enableImplicitXamlNamespaces;
		private readonly string[] _globalClrNamespaces;
		private readonly Dictionary<string, string[]>? _allXmlnsDefinitions;

		/// <summary>
		/// Information about types used in .Apply() scenarios
		/// </summary>
		/// <remarks>
		/// The key of the dictionary is the globalized fully qualified name.
		/// </remarks>
		private readonly Dictionary<string, int> _xamlAppliedTypes = new();

		private readonly bool _isWasm;

		private readonly string _preserveProperties;

		/// <summary>
		/// If set, code generated from XAML will be annotated with the source method and line # in this file, for easier debugging.
		/// </summary>
		private readonly bool _shouldAnnotateGeneratedXaml;
		private static readonly Regex splitRegex = new Regex(@"\s*,\s*|\s+");

		private string ParseContextPropertyAccess =>
			 (_isTopLevelDictionary, _isInSingletonInstance) switch
			 {
				 (true, false) => "{0}{1}.GlobalStaticResources.{2}.{3}()".InvariantCultureFormat(
					GlobalPrefix,
					_defaultNamespace,
					SingletonClassName,
					XamlCodeGeneration.ParseContextGetterMethod
				),
				 (true, true) => "this.{0}".InvariantCultureFormat(XamlCodeGeneration.ParseContextPropertyName),
				 _ => "{0}{1}.GlobalStaticResources.{2}".InvariantCultureFormat(
					GlobalPrefix,
					_defaultNamespace,
					XamlCodeGeneration.ParseContextPropertyName
				)
			 };

		private string SingletonInstanceAccess => _isInSingletonInstance ?
			"this" :
			"{0}{1}.GlobalStaticResources.{2}.Instance".InvariantCultureFormat(
					GlobalPrefix,
					_defaultNamespace,
					SingletonClassName
				);

		/// <summary>
		/// Name to use for inner singleton containing top-level ResourceDictionary properties
		/// </summary>
		private string SingletonClassName => $"ResourceDictionarySingleton__{_fileDefinition.UniqueID}";

		private const string DictionaryProviderInterfaceName = "global::Uno.UI.IXamlResourceDictionaryProvider";

		private string Field(string type, string name)
			=> $"private {type} {name} {(_isHotReloadEnabled ? "{ get; set; }" : ";")}";

		public XamlCodeGeneration Generation { get; }

		public XamlFileGenerator(
			XamlCodeGeneration generation,
			XamlFileDefinition file,
			string targetPath,
			string defaultNamespace,
			RoslynMetadataHelper metadataHelper,
			string fileUniqueId,
			string[] analyzerSuppressions,
			ResourceDetailsCollection resourceDetailsCollection,
			XamlGlobalStaticResourcesMap globalStaticResourcesMap,
			bool isUiAutomationMappingEnabled,
			Dictionary<string, string[]> uiAutomationMappings,
			string defaultLanguage,
			bool shouldWriteErrorOnInvalidXaml,
			bool isWasm,
			bool isHotReloadEnabled,
			bool isDesignTimeBuild,
			bool isInsideMainAssembly,
			bool shouldAnnotateGeneratedXaml,
			bool isUnoAssembly,
			bool isUnoFluentAssembly,
			bool enableFuzzyMatching,
			bool disableBindableTypeProvidersGeneration,
			bool enableAlcAppSupport,
			GeneratorExecutionContext generatorContext,
			bool xamlResourcesTrimming,
			IDictionary<INamedTypeSymbol, XamlType> xamlTypeToXamlTypeBaseMap,
			string[] includeXamlNamespaces,
			bool enableImplicitXamlNamespaces = false,
			string[]? globalClrNamespaces = null,
			Dictionary<string, string[]>? allXmlnsDefinitions = null)
		{
			Generation = generation;
			_fileDefinition = file;
			_defaultNamespace = defaultNamespace;
			_metadataHelper = metadataHelper;
			_fileUniqueId = fileUniqueId;
			_analyzerSuppressions = analyzerSuppressions;
			_resourceDetailsCollection = resourceDetailsCollection;
			_globalStaticResourcesMap = globalStaticResourcesMap;
			_isUiAutomationMappingEnabled = isUiAutomationMappingEnabled;
			_uiAutomationMappings = uiAutomationMappings;
			_defaultLanguage = defaultLanguage.IsNullOrEmpty() ? "en-US" : defaultLanguage;
			_isHotReloadEnabled = isHotReloadEnabled;
			_isInsideMainAssembly = isInsideMainAssembly;
			_isDesignTimeBuild = isDesignTimeBuild;
			_shouldAnnotateGeneratedXaml = shouldAnnotateGeneratedXaml;
			_enableFuzzyMatching = enableFuzzyMatching;
			_generatorContext = generatorContext;
			_xamlResourcesTrimming = xamlResourcesTrimming;
			_xamlTypeToXamlTypeBaseMap = xamlTypeToXamlTypeBaseMap;
			_includeXamlNamespaces = includeXamlNamespaces;
			_disableBindableTypeProvidersGeneration = disableBindableTypeProvidersGeneration;
			_enableAlcAppSupport = enableAlcAppSupport;
			_enableImplicitXamlNamespaces = enableImplicitXamlNamespaces;
			_globalClrNamespaces = globalClrNamespaces ?? Array.Empty<string>();
			_allXmlnsDefinitions = allXmlnsDefinitions;

			InitCaches();

			_relativePath = PathHelper.GetRelativePath(targetPath, _fileDefinition.FilePath);
			ShouldWriteErrorOnInvalidXaml = shouldWriteErrorOnInvalidXaml;

			_isWasm = isWasm;

			_isUnoAssembly = isUnoAssembly;
			_isUnoFluentAssembly = isUnoFluentAssembly;

			_preserveProperties = $"{GlobalPrefix}{_defaultNamespace}.GlobalStaticResources.__PreserveProperties";
		}

		private void TryGenerateWarningForInconsistentBaseType(IndentedStringBuilder writer, XamlObjectDefinition topLevelControl)
		{
			EnsureXClassName();

			// Suppress warning when code-behind was auto-generated (base type is known from XAML root)
			if (Generation.AutoGeneratedCodeBehindFiles.ContainsKey(_fileDefinition.UniqueID))
			{
				return;
			}

			var xamlDefinedBaseType = GetType(topLevelControl.Type);
			var classDefinedBaseType = _xClassName.Symbol?.BaseType;

			if (!SymbolEqualityComparer.Default.Equals(xamlDefinedBaseType, classDefinedBaseType))
			{
				var locations = _xClassName.Symbol?.Locations;
				var fullClassName = _xClassName.Namespace + "." + _xClassName.ClassName;
				if (locations != null && locations.Value.Length > 0)
				{
					var diagnostic = Diagnostic.Create(XamlCodeGenerationDiagnostics.GenericXamlWarningRule,
													   locations.Value[0],
													   $"{fullClassName} does not explicitly define the {xamlDefinedBaseType} base type in code behind.");
					_generatorContext.ReportDiagnostic(diagnostic);
				}
				else
				{
					writer.AppendLineIndented($"#warning {fullClassName} does not explicitly define the {xamlDefinedBaseType} base type in code behind.");
				}
			}
		}

		public (SourceText? code, IEnumerable<XamlGenerationException> errors) GenerateFile()
		{
			try
			{
				var writer = new IndentedStringBuilder();
				_errors.Clear();

				writer.AppendLineIndented("// <autogenerated />");

				AnalyzerSuppressionsGenerator.Generate(writer, _analyzerSuppressions);

				writer.AppendLineIndented("#pragma warning disable CS0114");
				writer.AppendLineIndented("#pragma warning disable CS0108");
				if (_generatorContext.GetMSBuildPropertyValue("_IsUnoUISolution") == "true")
				{
					// Uno.UI's boxing analyzer would otherwise flag the literals we emit here, which no
					// hand-edit can fix.
					writer.AppendLineIndented("#pragma warning disable UnoInternal0002");
				}

				writer.AppendLineIndented("using System;");
				writer.AppendLineIndented("using System.Collections.Generic;");
				writer.AppendLineIndented("using System.Diagnostics;");
				writer.AppendLineIndented("using System.Linq;");
				writer.AppendLineIndented("using Uno.UI;");
				writer.AppendLineIndented("using Uno.UI.Xaml;");

				//TODO Determine the list of namespaces to use
				foreach (var ns in XamlConstants.Namespaces.All)
				{
					writer.AppendLineIndented($"using {ns};");
				}

				writer.AppendLineIndented("using Uno.Extensions;");
				writer.AppendLineIndented("using Uno;");
				writer.AppendLineIndented("using Uno.UI.Helpers;");
				writer.AppendLineIndented("using Uno.UI.Helpers.Xaml;");

				writer.AppendLineInvariantIndented("using {0};", _defaultNamespace);

				// For Subclass build functionality.
				// _View is the return type of every generated FrameworkTemplate builder, and those
				// builders are converted to Uno.UI.FrameworkTemplateBuilder, which returns UIElement.
				// Native view rendering is gone, so UIElement is the only correct alias on every target.
				writer.AppendLineIndented("");
				writer.AppendLineIndented("using _View = Microsoft.UI.Xaml.UIElement;");

				writer.AppendLineIndented("");

				var topLevelControl = _fileDefinition.Objects.First();

				BuildNameCache(topLevelControl);

				if (topLevelControl.Type.Name == "ResourceDictionary")
				{
					_isTopLevelDictionary = true;
					_xClassName = FindClassName(topLevelControl);

					using (TrySetDefaultBindMode(topLevelControl))
					{
						BuildResourceDictionaryBackingClass(writer, topLevelControl);
						BuildTopLevelResourceDictionary(writer, topLevelControl);
					}
				}
				else
				{
					_xClassName = GetClassName(topLevelControl);

					using (writer.BlockInvariant("namespace {0}", _xClassName.Namespace))
					{
						TryGenerateWarningForInconsistentBaseType(writer, topLevelControl);

						var controlBaseType = GetType(topLevelControl.Type);

						using (writer.BlockInvariant("partial class {0} : {1}", _xClassName.ClassName, controlBaseType.GetFullyQualifiedTypeIncludingGlobal()))
						{
							BuildBaseUri(writer);

							using (Scope(_xClassName.Namespace, _xClassName.ClassName))
							{
								using var scopeAutoDisposable = LogicalScope(topLevelControl);

								BuildInitializeComponent(writer, topLevelControl, controlBaseType);

								Safely(BuildPartials, writer);

								Safely(BuildMethods, writer);

								Safely(BuildBackingFields, writer);

								Safely(() => BuildChildSubclasses(writer));

								Safely(BuildComponentFields, writer);

								Safely(BuildCompiledBindings, writer);

								Safely(BuildXBindTryGetDeclarations, writer);
							}
						}

						if (_isHotReloadEnabled && Generation.IOSViewSymbol.Value is not null)
						{
							// Workaround for HR behaving incorrectly on iOS
							// https://github.com/xamarin/xamarin-macios/issues/22102

							using (writer.BlockInvariant($"namespace __internal"))
							{
								writer.AppendLineIndented("/// <remarks>Internal Use for iOS only.</remarks>");
								writer.AppendLineIndented("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
								writer.AppendLineIndented("[global::System.Diagnostics.DebuggerNonUserCodeAttribute()]");
								using (writer.BlockInvariant($"static partial class __{_xClassName.ClassName}_Dummy"))
								{
									using (writer.BlockInvariant("private static class Dummy_Bindings"))
									{
										writer.AppendLineIndented("private static object Owner { get; set; }");
									}
								}
							}
						}
					}
				}

				Safely(BuildXamlApplyBlocks, writer);

				// var formattedCode = ReformatCode(writer.ToString());
				return (new StringBuilderBasedSourceText(writer.Builder), _errors.ToList());
			}
			catch (Exception globalError) when (globalError is not OperationCanceledException)
			{
				return (null, [new XamlGenerationException($"Processing failed for file {_fileDefinition.FilePath}", globalError, _fileDefinition)]);
			}
		}

		/// <summary>
		/// Builds the BaseUri strings constants to be set to all FrameworkElement instances
		/// </summary>
		private void BuildBaseUri(IIndentedStringBuilder writer)
		{
			var assembly = _isInsideMainAssembly ? "" : _generatorContext.Compilation.AssemblyName + "/";

			// Note that the assembly name is lower-cased in order for file resolution on case-sensitive file systems to work.
			writer.AppendLineIndented("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
			writer.AppendLineInvariantIndented($"private const string __baseUri_prefix_{_fileUniqueId} = \"ms-appx:///{assembly}\";");
			writer.AppendLineIndented("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
			writer.AppendLineInvariantIndented($"private const string __baseUri_{_fileUniqueId} = \"ms-appx:///{assembly}{_fileDefinition.TargetFilePath.TrimStart("/")}\";");
		}

		private void BuildInitializeComponent(IndentedStringBuilder writer, XamlObjectDefinition topLevelControl, INamedTypeSymbol controlBaseType)
		{
			writer.AppendLineIndented("private global::Microsoft.UI.Xaml.NameScope __nameScope = new global::Microsoft.UI.Xaml.NameScope();");

			AnalyzerSuppressionsGenerator.GenerateTrimExclusions(writer);
			using (writer.BlockInvariant($"private void InitializeComponent()"))
			{
				if (IsApplication(controlBaseType))
				{
					Safely(() => BuildApplicationInitializerBody(writer, topLevelControl));
				}
				else
				{
					Safely(() => BuildGenericControlInitializerBody(writer, topLevelControl));
					Safely(() => BuildNamedResources(writer, _namedResources));
				}

				EnsureXClassName();
				Safely(() => BuildCompiledBindingsInitializer(writer, controlBaseType));
			}
		}

		private void BuildXamlApplyBlocks(IIndentedStringBuilder writer)
		{
			TryAnnotateWithGeneratorSource(writer);

			if (!_isHotReloadEnabled)
			{
				using (writer.BlockInvariant("namespace {0}", _defaultNamespace))
				{
					using (writer.BlockInvariant("static class {0}XamlApplyExtensions", _fileUniqueId))
					{
						if (!UseMarkupHelpers)
						{
							writer.AppendLineIndented("public delegate void XamlApplyDispatcher(int id, object instance, global::Microsoft.UI.Xaml.NameScope nameScope, global::Uno.UI.TemplateMaterializationSettings settings, object owner);");
						}

						foreach (var typeInfo in _xamlAppliedTypes)
						{
							writer.AppendLineIndented($"[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]");
							using (writer.BlockInvariant(
								$"public static {typeInfo.Key} {_fileUniqueId}_XamlApply(this {typeInfo.Key} instance, {DispatcherType} dispatcher, int id, global::Microsoft.UI.Xaml.NameScope nameScope, global::Uno.UI.TemplateMaterializationSettings settings, object owner)"
							))
							{
								writer.AppendLineIndented($"dispatcher(id, instance, nameScope, settings, owner);");
								writer.AppendLineIndented($"return instance;");
							}

							writer.AppendLineIndented($"public delegate void XamlApplyHandler{typeInfo.Value}({typeInfo.Key} instance);");

							writer.AppendLineIndented($"[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]");
							using (writer.BlockInvariant(
								$"public static {typeInfo.Key} {_fileUniqueId}_XamlApply(this {typeInfo.Key} instance, XamlApplyHandler{typeInfo.Value} handler)"
							))
							{
								writer.AppendLineIndented($"handler(instance);");
								writer.AppendLineIndented($"return instance;");
							}
						}
					}
				}
			}
		}

		/// <summary>
		/// Processes the 'App.xaml' file.
		/// </summary>
		private void BuildApplicationInitializerBody(IIndentedStringBuilder writer, XamlObjectDefinition topLevelControl)
		{
			writer.AppendLineIndented($"var __that = this;");

			InitializeRemoteControlClient(writer);

			if (_enableAlcAppSupport)
			{
				writer.AppendLineIndented($"var __currentAlc = global::System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(typeof(global::{_defaultNamespace}.GlobalStaticResources).Assembly);");
				writer.AppendLineIndented($"var __isDefaultAlc = __currentAlc == global::System.Runtime.Loader.AssemblyLoadContext.Default;");

				using (writer.BlockInvariant($"if (__isDefaultAlc)"))
				{
					GenerateDefaultAlcInitialization(writer);
				}
				using (writer.BlockInvariant($"else"))
				{
					ApplyAppGlobalResources();

					if (!_isDesignTimeBuild && !_disableBindableTypeProvidersGeneration)
					{
						// In secondary AssemblyLoadContext (ALC), BindableMetadata.Provider is set to null to prevent
						// sharing bindable type metadata across ALC boundaries. This avoids issues with type resolution
						// and ensures that data binding metadata is only available in the default ALC. As a result,
						// reflection-based data binding may not function in secondary ALCs (e.g., plugin or hot-reload scenarios).
						writer.AppendLineIndented($"global::Uno.UI.DataBinding.BindableMetadata.Provider = null;");
					}
				}
			}
			else
			{
				// No ALC support - generate default initialization directly
				GenerateDefaultAlcInitialization(writer);
			}

			if (_enableAlcAppSupport)
			{
				// Wrap resource building with the ambient ALC context so that any
				// ResourceDictionary.Source setter or fallback RetrieveDictionaryForSource call
				// during initialization can find resources in the correct ALC-scoped registry.
				using (writer.BlockInvariant($"using (global::Uno.UI.ResourceResolver.SetResolutionContext(__currentAlc))"))
				{
					RegisterAndBuildResources(writer, topLevelControl, isInInitializer: false);
					Safely(() => BuildProperties(writer, topLevelControl, isInline: false));
				}
			}
			else
			{
				RegisterAndBuildResources(writer, topLevelControl, isInInitializer: false);
				Safely(() => BuildProperties(writer, topLevelControl, isInline: false));
			}

			if (_isHotReloadEnabled && FindResourcesMember(topLevelControl)?.OwnDictionaryDeclaration is { } resourcesDeclaration)
			{
				// The Application doesn't go through BuildExtendedProperties, where the location of the
				// dictionary declared in the Resources property is stamped for the other objects.
				TrySetOriginalSourceLocation(writer, "Resources", resourcesDeclaration);
			}

			if (_enableAlcAppSupport)
			{
				using (writer.BlockInvariant($"if (__isDefaultAlc)"))
				{
					GenerateDefaultAlcPostInitialization(writer);
				}
			}
			else
			{
				GenerateDefaultAlcPostInitialization(writer);
			}

			void GenerateDefaultAlcInitialization(IIndentedStringBuilder w)
			{
				TryAnnotateWithGeneratorSource(w);
				GenerateApiExtensionRegistrations(w);

				GenerateResourceLoader(w);
				w.AppendLine();
				ApplyLiteralProperties();
				w.AppendLine();

				ApplyAppGlobalResources();

				if (!_isDesignTimeBuild && !_disableBindableTypeProvidersGeneration)
				{
					w.AppendLineIndented($"global::Uno.UI.DataBinding.BindableMetadata.Provider = new global::{_defaultNamespace}.BindableMetadataProvider();");
				}
			}

			void GenerateDefaultAlcPostInitialization(IIndentedStringBuilder w)
			{
				ApplyFontsOverride(w);

				if (_isUiAutomationMappingEnabled)
				{
					w.AppendLineIndented("global::Uno.UI.FrameworkElementHelper.IsUiAutomationMappingEnabled = true;");
				}

				AttachUnhandledExceptionHandler();
			}

			void ApplyAppGlobalResources()
			{
				writer.AppendLineIndented($"global::{_defaultNamespace}.GlobalStaticResources.Initialize();");
				writer.AppendLineIndented($"global::{_defaultNamespace}.GlobalStaticResources.RegisterResourceDictionariesBySourceLocal();");
			}

			void ApplyLiteralProperties()
			{
				writer.AppendLineIndented("this");

				using (var blockWriter = CreateApplyBlock(writer, topLevelControl))
				{
					blockWriter.AppendLineInvariantIndented(
						"// Source {0} (Line {1}:{2})",
						_relativePath,
						topLevelControl.LineNumber,
						topLevelControl.LinePosition
					);
					BuildLiteralProperties(blockWriter, topLevelControl, blockWriter.AppliedParameterName);
				}

				writer.AppendLineIndented(";");
			}

			void AttachUnhandledExceptionHandler()
			{
				writer.Append($"#if DEBUG && !DISABLE_GENERATED_UNHANDLED_EXCEPTION_HANDLER");
				writer.AppendLine();
				writer.AppendLineIndented($"UnhandledException += (s, e) =>");
				writer.AppendLineIndented("{");
				writer.Indent();
				using (writer.BlockInvariant("if (global::System.Diagnostics.Debugger.IsAttached)"))
				{
					writer.AppendLineIndented("global::System.Diagnostics.Debug.WriteLine(e.Exception);");
					writer.Append("#if !DISABLE_XAML_GENERATED_BREAK_ON_UNHANDLED_EXCEPTION");
					writer.AppendLine();
					writer.AppendLineIndented("global::System.Diagnostics.Debugger.Break();");
					writer.Append("#endif");
					writer.AppendLine();
				}
				writer.Indent(-1);
				writer.AppendLineIndented("};");
				writer.Append($"#endif");
				writer.AppendLine();
			}
		}

		/// <summary>
		/// Override font properties at the end of the app.xaml ctor.
		/// </summary>
		/// <param name="writer"></param>
		private void ApplyFontsOverride(IIndentedStringBuilder writer)
		{
			if (_generatorContext.GetMSBuildPropertyValue("UnoPlatformDefaultSymbolsFontFamily") is { Length: > 0 } fontOverride)
			{
				writer.AppendLineInvariantIndented($"global::Uno.UI.FeatureConfiguration.Font.SymbolsFont = \"{fontOverride}\";");
			}
		}

		private void GenerateApiExtensionRegistrations(IIndentedStringBuilder writer)
		{
			var apiExtensionAttributeSymbol = _metadataHelper.FindTypeByFullName("Uno.Foundation.Extensibility.ApiExtensionAttribute");

			var query = from ext in _metadataHelper.Compilation.ExternalReferences
						let sym = _metadataHelper.Compilation.GetAssemblyOrModuleSymbol(ext) as IAssemblySymbol
						where sym != null
						from attribute in sym.GetAllAttributes()
						where SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, apiExtensionAttributeSymbol)
						select (Assembly: sym, Registration: attribute.ConstructorArguments);

			foreach (var (assembly, registration) in query)
			{
				// The registration is emitted into this project's code, which can only name types it can see.
				if (FindInaccessibleType(registration) is { } inaccessibleType)
				{
					_generatorContext.ReportDiagnostic(Diagnostic.Create(
						XamlCodeGenerationDiagnostics.InaccessibleApiExtensionRule,
						Location.None,
						registration.ElementAt(0).Value,
						assembly.Name,
						inaccessibleType.ToDisplayString()));
					continue;
				}

				if (registration.Length == 2)
				{
					writer.AppendLineIndented($"global::Uno.Foundation.Extensibility.ApiExtensibility.Register(typeof(global::{registration.ElementAt(0).Value}), o => new global::{registration.ElementAt(1).Value}(o));");
				}
				else if (registration.Length == 3)
				{
					writer.AppendLineIndented($"global::Uno.Foundation.Extensibility.ApiExtensibility.Register<global::{registration.ElementAt(2).Value}>(typeof(global::{registration.ElementAt(0).Value}), o => new global::{registration.ElementAt(1).Value}(o));");
				}
				else if (registration.Length == 4)
				{
					writer.AppendLineIndented($"if (OperatingSystem.IsOSPlatform(\"{registration.ElementAt(3).Value}\"))");
					writer.AppendLineIndented("{");
					using (writer.Indent())
					{
						if (registration.ElementAt(3).Value is not null)
						{
							writer.AppendLineIndented($"global::Uno.Foundation.Extensibility.ApiExtensibility.Register<global::{registration.ElementAt(2).Value}>(typeof(global::{registration.ElementAt(0).Value}), o => new global::{registration.ElementAt(1).Value}(o));");
						}
						else
						{
							writer.AppendLineIndented($"global::Uno.Foundation.Extensibility.ApiExtensibility.Register(typeof(global::{registration.ElementAt(0).Value}), o => new global::{registration.ElementAt(1).Value}(o));");
						}
					}
					writer.AppendLineIndented("}");
				}
				else
				{
					throw new InvalidOperationException($"ApiExtensionAttribute should takes 2 to 4 arguments.");
				}
			}
		}

		private ITypeSymbol? FindInaccessibleType(ImmutableArray<TypedConstant> registration)
		{
			foreach (var argument in registration)
			{
				if (argument.Value is ITypeSymbol type
					&& !_metadataHelper.Compilation.IsSymbolAccessibleWithin(type, _metadataHelper.Compilation.Assembly))
				{
					return type;
				}
			}

			return null;
		}

		private void InitializeRemoteControlClient(IIndentedStringBuilder writer)
		{
			if (IsInsideUnoSolution(_generatorContext))
			{
				// Inside the Uno Solution we do not start the remote control
				// client, as the location of the RC server is not coming from 
				// a nuget package.
				writer.AppendLineIndented($"// Automatic remote control startup is disabled");
			}
			else if (_isHotReloadEnabled)
			{
				if (_metadataHelper.FindTypeByFullName("Uno.UI.RemoteControl.RemoteControlClient") != null)
				{
					writer.AppendLineIndented($"global::Uno.UI.RemoteControl.RemoteControlClient.Initialize(GetType());");
				}
				else
				{
					writer.AppendLineIndented($"// Remote control client is disabled (Type Uno.UI.RemoteControl.RemoteControlClient cannot be found)");
				}
			}
		}
		private static bool IsInsideUnoSolution(GeneratorExecutionContext context)
			=> context.GetMSBuildPropertyValue("_IsUnoUISolution") == "true";

		private void GenerateResourceLoader(IIndentedStringBuilder writer)
		{
			TryAnnotateWithGeneratorSource(writer);
			writer.AppendLineIndented($"global::Windows.ApplicationModel.Resources.ResourceLoader.DefaultLanguage = \"{_defaultLanguage}\";");

			writer.AppendLineIndented($"global::Windows.ApplicationModel.Resources.ResourceLoader.AddLookupAssembly(GetType().Assembly);");

			foreach (var reference in _metadataHelper.Compilation.References)
			{
				if (_metadataHelper.Compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol assembly)
				{
					BuildResourceLoaderFromAssembly(writer, assembly);
				}
				else
				{
					throw new InvalidOperationException($"Unsupported resource type for {reference.Display} ({reference.GetType()})");
				}
			}
		}

		private void BuildResourceLoaderFromAssembly(IIndentedStringBuilder writer, IAssemblySymbol assembly)
		{
			var unoHasLocalizationResourcesAttribute = assembly.GetAttributes().FirstOrDefault(a =>
				SymbolEqualityComparer.Default.Equals(a.AttributeClass, Generation.AssemblyMetadataSymbol.Value)
				&& a.ConstructorArguments.Length == 2
				&& a.ConstructorArguments[0].Value is "UnoHasLocalizationResources");
			var unoHasLocalizationResourcesAttributeDefined = unoHasLocalizationResourcesAttribute is not null;

			var hasUnoHasLocalizationResourcesAttributeEnabled = unoHasLocalizationResourcesAttribute
				?.ConstructorArguments[1]
				.Value
				?.ToString()
				.Equals("True", StringComparison.OrdinalIgnoreCase) ?? false;

			// Legacy behavior relying on the fact that GlobalStaticResources is generated using the default namespace.
			var globalStaticResourcesSymbol = assembly.GetTypeByMetadataName(assembly.Name + ".GlobalStaticResources");

			if (
				// The assembly contains resources to be used
				hasUnoHasLocalizationResourcesAttributeEnabled

				// The assembly does not have the UnoHasLocalizationResources attribute defined, but
				// may still contain resources as it may have been built with a previous version of Uno.
				|| (!unoHasLocalizationResourcesAttributeDefined && globalStaticResourcesSymbol is not null)
			)
			{
				if (_isWasm)
				{
					var anchorType = globalStaticResourcesSymbol
						?? assembly
							.Modules
							.First()
							.GlobalNamespace
							.GetNamespaceTypes()
							.FirstOrDefault(s => s.IsLocallyPublic(_metadataHelper.Compilation.Assembly.Modules.First()));

					if (anchorType is INamedTypeSymbol namedSymbol)
					{
						// Use a public type to get the assembly to work around a WASM assembly loading issue
						writer.AppendLineIndented(
							$"global::Windows.ApplicationModel.Resources.ResourceLoader" +
							$".AddLookupAssembly(typeof(global::{namedSymbol.GetFullyQualifiedTypeExcludingGlobal()}).Assembly);"
						);
					}
				}
				else
				{
					writer.AppendLineIndented($"global::Windows.ApplicationModel.Resources.ResourceLoader.AddLookupAssembly(global::System.Reflection.Assembly.Load(\"{assembly.Name}\"));");
				}
			}
		}

		/// <summary>
		/// Processes a top-level control definition.
		/// </summary>
		/// <param name="writer">String builder</param>
		/// <param name="topLevelControl">The top-level xaml object</param>
		/// <param name="isDirectUserControlChild">True if the defined control directly inherits from UserControl.</param>
		private void BuildGenericControlInitializerBody(IIndentedStringBuilder writer, XamlObjectDefinition topLevelControl)
		{
			TryAnnotateWithGeneratorSource(writer);

			if (FindMember(topLevelControl, "Load") is { } xLoadMember)
			{
				AddError("x:Load cannot be used on the root of a Page, User Control or DataTemplate, or direct children of a Resource Dictionary, and can only be used on elements of type UIElement or FlyoutBase", xLoadMember);
			}

			// OnInitializeCompleted() seems to be used by some older code as a substitute for the constructor for UserControls, which are optimized out of the visual tree.
			RegisterPartial("void OnInitializeCompleted()");

			var topLevelControlType = GetType(topLevelControl.Type);
			if (!IsWindow(topLevelControlType)) // Window is not a DependencyObject
			{
				writer.AppendLineIndented("NameScope.SetNameScope(this, __nameScope);");
			}
			writer.AppendLineIndented("var __that = this;");
			TrySetParsing(writer, topLevelControlType, isInitializer: false);

			using (TrySetDefaultBindMode(topLevelControl))
			{
				RegisterAndBuildResources(writer, topLevelControl, isInInitializer: false);
				Safely(() => BuildProperties(writer, topLevelControl, isInline: false, useBase: true));

				writer.AppendLineIndented(";");
				writer.AppendLineIndented("");

				if (BuildInlineLocalizedProperties(writer, topLevelControl, topLevelControlType,
						isInInitializer: false))
				{
					writer.AppendLineIndented("");
				}

				writer.AppendLineIndented("this");

				using (var blockWriter = CreateApplyBlock(writer, topLevelControl))
				{
					blockWriter.AppendLineInvariantIndented(
						"// Source {0} (Line {1}:{2})",
						_relativePath,
						topLevelControl.LineNumber,
						topLevelControl.LinePosition
					);

					BuildLiteralProperties(blockWriter, topLevelControl, blockWriter.AppliedParameterName);
				}

				BuildExtendedProperties(writer, topLevelControl, useGenericApply: true);
			}

			writer.AppendLineIndented(";");

			if (IsWindow(topLevelControlType)) // Window is not a DependencyObject
			{
				writer.AppendLineIndented("if (__that.Content != null)");
				using var _ = writer.Block();
				writer.AppendLineIndented("NameScope.SetNameScope(__that.Content, __nameScope);");
			}

			writer.AppendLineIndented("OnInitializeCompleted();");
		}

		private void BuildPartials(IIndentedStringBuilder writer)
		{
			TryAnnotateWithGeneratorSource(writer);
			foreach (var partialDefinition in _partials)
			{
				writer.AppendLineIndented($"partial {partialDefinition};");
			}
		}

		private void BuildXBindTryGetDeclarations(IIndentedStringBuilder writer)
		{
			foreach (var xBindMethodDeclaration in CurrentScope.XBindTryGetMethodDeclarations)
			{
				writer.AppendMultiLineIndented(xBindMethodDeclaration);
			}
		}

		private void BuildMethods(IIndentedStringBuilder writer)
		{
			TryAnnotateWithGeneratorSource(writer);
			foreach (var callback in CurrentScope.Methods)
			{
				callback(writer);
				writer.AppendLine();
			}

			BuildApplyDispatch(writer);
		}

		/// <summary>
		/// The delegate type of dispatch methods: the one of Uno.UI when it has it, which lets its helpers call back into a case.
		/// </summary>
		private string DispatcherType => UseMarkupHelpers
			? "global::Uno.UI.Helpers.XamlApplyDispatcher"
			: $"global::{_defaultNamespace}.{_fileUniqueId}XamlApplyExtensions.XamlApplyDispatcher";

		private const string TemplateMemberCreatedStatement = "global::Uno.UI.Helpers.MarkupHelper.OnTemplateMemberCreated(__p1, __settings);";

		/// <summary>
		/// Builds the method that runs the apply blocks of the current scope, each one a case selected by index.
		/// </summary>
		private void BuildApplyDispatch(IIndentedStringBuilder writer)
		{
			var cases = CurrentScope.ApplyCases;
			if (cases.Count == 0)
			{
				return;
			}

			var dispatcherType = DispatcherType;
			var member = XamlLazyApplyBlockIIndentedStringBuilder.DispatcherMember;
			var method = XamlLazyApplyBlockIIndentedStringBuilder.DispatchMethod;

			writer.AppendLineIndented($"private {dispatcherType} {member}Field;");
			writer.AppendLineIndented($"private {dispatcherType} {member} => {member}Field ??= {method};");

			AnalyzerSuppressionsGenerator.GenerateTrimExclusions(writer);
			using (writer.BlockInvariant($"private void {method}(int __id, object __instance, global::Microsoft.UI.Xaml.NameScope __nameScope, global::Uno.UI.TemplateMaterializationSettings __settings, object __owner)"))
			{
				writer.AppendLineIndented("var __that = this;");

				// Every member of a template reports its creation first: once here rather than once per case.
				// Lazy cases have a negative id: their object reported its creation when its own case ran.
				var isTemplateMember = cases.All(c => c is null or { IsLazy: true } || c.Body.TrimStart().StartsWith(TemplateMemberCreatedStatement, StringComparison.Ordinal));
				if (isTemplateMember)
				{
					var condition = cases.Any(c => c is { IsLazy: true }) ? "if (__id >= 0) " : "";
					writer.AppendLineIndented($"{condition}{GlobalPrefix}Uno.UI.Helpers.MarkupHelper.OnTemplateMemberCreated(({XamlConstants.Types.DependencyObject})__instance, __settings);");
				}

				using (writer.BlockInvariant("switch (__id)"))
				{
					for (var i = 0; i < cases.Count; i++)
					{
						if (cases[i] is not { } applyCase)
						{
							continue;
						}

						writer.AppendLineIndented($"case {(applyCase.IsLazy ? ~i : i)}:");
						using (writer.BlockInvariant(""))
						{
							writer.AppendLineIndented($"var __p1 = ({applyCase.AppliedType})__instance;");
							if (applyCase.OwnerAlias is { } ownerAlias)
							{
								writer.AppendLineIndented($"var {ownerAlias} = __owner;");
							}

							var body = applyCase.Body;
							if (isTemplateMember && !applyCase.IsLazy)
							{
								body = body.Remove(body.IndexOf(TemplateMemberCreatedStatement, StringComparison.Ordinal), TemplateMemberCreatedStatement.Length);
							}

							writer.AppendMultiLineIndented(body);
							writer.AppendLineIndented("return;");
						}
					}
				}
			}
		}

		/// <summary>
		/// Whether a named element gets a typed property next to its subject. Nothing reads that property in a class
		/// declared for a template, where it only costs two accessors per element. Hot Reload keeps it, to avoid rude edits.
		/// </summary>
		private bool HasNamedElementProperties => _isHotReloadEnabled || !CurrentScope.IsSubclass;

		private bool? _useMarkupHelpers;

		/// <summary>
		/// Whether the referenced Uno.UI has the helpers that do the work of several generated statements in one call.
		/// </summary>
		private bool UseMarkupHelpers => _useMarkupHelpers ??= !_isHotReloadEnabled
			&& _metadataHelper.FindTypeByFullName("Uno.UI.Helpers.MarkupHelper") is { } markupHelper
			&& markupHelper.GetMembers("SetTemplateBinding").Length > 0;

		private void BuildBackingFields(IIndentedStringBuilder writer)
		{
			TryAnnotateWithGeneratorSource(writer);
			foreach (var backingFieldDefinition in CurrentScope.BackingFields.Distinct().OrderBy(f => f.Name, StringComparer.Ordinal))
			{
				var fieldName = SanitizeResourceName(backingFieldDefinition.Name);
				if (fieldName != null)
				{
					CurrentScope.ReferencedElementNames.Remove(fieldName);
				}

				if (_isHotReloadEnabled)
				{
					// We use a property for HR so we can remove them without causing rude edit.
					// We also avoid property initializer as they are known to cause issue with HR: https://github.com/dotnet/roslyn/issues/79320
					writer.AppendMultiLineIndented($$"""
						private global::Microsoft.UI.Xaml.Data.ElementNameSubject _{{fieldName}}SubjectBackingPseudoField { get; set; }
						private global::Microsoft.UI.Xaml.Data.ElementNameSubject _{{fieldName}}Subject
						{
							get => _{{fieldName}}SubjectBackingPseudoField ??= new global::Microsoft.UI.Xaml.Data.ElementNameSubject(isRuntimeBound: false, name: "{{fieldName}}");
						}
						{{FormatAccessibility(backingFieldDefinition.Accessibility)}} {{backingFieldDefinition.GlobalizedTypeName}} {{fieldName}}
						{
							get => ({{backingFieldDefinition.GlobalizedTypeName}})_{{fieldName}}Subject.ElementInstance;
							set => _{{fieldName}}Subject.ElementInstance = value;
						}
						""");
				}
				else if (!HasNamedElementProperties)
				{
					writer.AppendLineIndented($"private readonly global::Microsoft.UI.Xaml.Data.ElementNameSubject _{fieldName}Subject = new global::Microsoft.UI.Xaml.Data.ElementNameSubject(isRuntimeBound: false, name: \"{fieldName}\");");
				}
				else
				{
					writer.AppendMultiLineIndented($$"""
						private readonly global::Microsoft.UI.Xaml.Data.ElementNameSubject _{{fieldName}}Subject = new global::Microsoft.UI.Xaml.Data.ElementNameSubject(isRuntimeBound: false, name: "{{fieldName}}");
						{{FormatAccessibility(backingFieldDefinition.Accessibility)}} {{backingFieldDefinition.GlobalizedTypeName}} {{fieldName}}
						{
							get => ({{backingFieldDefinition.GlobalizedTypeName}})_{{fieldName}}Subject.ElementInstance;
							set => _{{fieldName}}Subject.ElementInstance = value;
						}
						""");
				}
			}

			foreach (var remainingReference in CurrentScope.ReferencedElementNames.OrderBy(f => f, StringComparer.Ordinal))
			{
				// Create load-time subjects for ElementName references not in local scope
				if (_isHotReloadEnabled)
				{
					// We use a property for HR so we can remove them without causing rude edit.
					// We also avoid property initializer as they are known to cause issue with HR: https://github.com/dotnet/roslyn/issues/79320
					writer.AppendMultiLineIndented($$"""
						private global::Microsoft.UI.Xaml.Data.ElementNameSubject _{{remainingReference}}SubjectBackingPseudoField { get; set; }
						private global::Microsoft.UI.Xaml.Data.ElementNameSubject _{{remainingReference}}Subject
						{
							get => _{{remainingReference}}SubjectBackingPseudoField ??= new global::Microsoft.UI.Xaml.Data.ElementNameSubject(isRuntimeBound: true, name: "{{remainingReference}}");
						}
						""");
				}
				else
				{
					writer.AppendLineIndented($"private readonly global::Microsoft.UI.Xaml.Data.ElementNameSubject _{remainingReference}Subject = new global::Microsoft.UI.Xaml.Data.ElementNameSubject(isRuntimeBound: true, name: \"{remainingReference}\");");
				}
			}
		}

		private static readonly char[] ResourceInvalidCharacters = new[] { '.', '-', ':' };

		private static string? SanitizeResourceName(string? name)
		{
			if (name != null)
			{
				foreach (var c in ResourceInvalidCharacters)
				{
					name = name.Replace(c, '_');
				}
			}

			return name;
		}

		private void BuildChildSubclasses(IIndentedStringBuilder writer, bool isTopLevel = false, bool isSubSub = false)
		{
			_isInChildSubclass = true;
			TryAnnotateWithGeneratorSource(writer);
			var ns = $"{_defaultNamespace}.__Resources";
			using var _ = isTopLevel ? writer.BlockInvariant($"namespace {ns}") : null;

			// If _isHotReloadEnabled we generate it anyway so we can remove sub-classes without causing rude edit.
			if (!_isHotReloadEnabled && CurrentScope.Subclasses is not { Count: > 0 } && CurrentScope.SubclassBuilders is not { Count: > 0 })
			{
				return;
			}

			if (!isSubSub)
			{
				writer.AppendLineIndented("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
				writer.AppendLineIndented("[global::System.Runtime.CompilerServices.CreateNewOnMetadataUpdate]");
			}
			using (isSubSub ? null : writer.BlockInvariant($"{(isTopLevel ? "internal" : "private")} class {CurrentScope.SubClassesRoot}"))
			{
				foreach (var kvp in CurrentScope.Subclasses)
				{
					var className = kvp.Key;
					var contentOwner = kvp.Value.ContentOwner;

					using (TrySetDefaultBindMode(contentOwner.Owner, kvp.Value.DefaultBindMode))
					{
						using (Scope(ns, className, isSubclass: true))
						{
							AnalyzerSuppressionsGenerator.GenerateTrimExclusions(writer);
							writer.AppendLineIndented("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
							writer.AppendLineIndented("[global::System.Runtime.CompilerServices.CreateNewOnMetadataUpdate]");
							using (writer.BlockInvariant($"public class {className}"))
							{
								BuildBaseUri(writer);

								using (ResourceOwnerScope(declaredAsField: true))
								{
									writer.AppendLineIndented("global::Microsoft.UI.Xaml.NameScope __nameScope = new global::Microsoft.UI.Xaml.NameScope();");
									writer.AppendLineIndented($"global::System.Object {CurrentResourceOwner};");
									writer.AppendLineIndented($"{kvp.Value.ReturnType} __rootInstance = null;");

									using (writer.BlockInvariant($"public {kvp.Value.ReturnType} Build(object {CurrentResourceOwner}, global::Uno.UI.TemplateMaterializationSettings __settings)"))
									{
										writer.AppendLineIndented($"var __that = this;");
										writer.AppendLineIndented($"this.{CurrentResourceOwner} = {CurrentResourceOwner};");
										writer.AppendLineIndented("this.__rootInstance = ");

										// Is never considered in Global Resources because class encapsulation
										BuildChild(writer, contentOwner, contentOwner.Objects.First());

										writer.AppendLineIndented(";");

										BuildCompiledBindingsInitializerForTemplate(writer);

										using (writer.BlockInvariant("if (__rootInstance is DependencyObject d)"))
										{
											using (writer.BlockInvariant("if (global::Microsoft.UI.Xaml.NameScope.GetNameScope(d) == null)"))
											{
												writer.AppendLineIndented("global::Microsoft.UI.Xaml.NameScope.SetNameScope(d, __nameScope);");
												writer.AppendLineIndented("__nameScope.Owner = d;");
											}

											writer.AppendLineIndented("global::Uno.UI.FrameworkElementHelper.AddObjectReference(d, this);");
										}

										writer.AppendLineIndented("return __rootInstance;");
									}
								}

								BuildComponentFields(writer);

								BuildBackingFields(writer);

								BuildMethods(writer);

								BuildXBindTryGetDeclarations(writer);
							}

							// We generate the sub-sub-class registered by the sub-class of the current scope, but we generate them directly on the root-sub-class!
							// This is required for HR as roslyn tends to detect class move between sub-classes (even if unrelated at all),
							// having all of them at the root (with class name matching logical tree path) prevents such problem.
							BuildChildSubclasses(writer, isSubSub: true);
						}
					}
				}

				foreach (var subClass in CurrentScope.SubclassBuilders)
				{
					subClass(writer);
					writer.AppendLine();
				}
			}
		}

		/// <summary>
		/// The "OriginalSourceLocation" can be used like DebugParseContext (set via SetBaseUri) but for elements that aren't FrameworkElements
		/// </summary>
		/// <param name="preserveExisting">
		/// Keeps a location already carried by the instance, for the types that may stamp their own
		/// declaration site while being constructed.
		/// </param>
		private void TrySetOriginalSourceLocation(IIndentedStringBuilder writer, string element, IXamlLocation location, bool preserveExisting = false)
		{
			if (_isHotReloadEnabled)
			{
				var setLocation = $"global::Uno.UI.Helpers.MarkupHelper.SetElementProperty({element}, \"{XamlFilePathHelper.OriginalSourceLocationPropertyName}\", {GetSourceLocationLiteral(location)});";

				if (preserveExisting)
				{
					using (writer.BlockInvariant($"if (global::Uno.UI.Helpers.MarkupHelper.GetElementProperty<string>({element}, \"{XamlFilePathHelper.OriginalSourceLocationPropertyName}\") is null)"))
					{
						writer.AppendLineIndented(setLocation);
					}
				}
				else
				{
					writer.AppendLineIndented(setLocation);
				}
			}
		}

		/// <summary>
		/// The "file:///" URI of the current file.
		/// </summary>
		private string FileUri => _fileUri ??= $"file:///{_fileDefinition.FilePath.Replace("\\", "/")}";

		/// <summary>
		/// The URI of the current file, as a C# string literal.
		/// </summary>
		/// <remarks>
		/// Formatted as a literal rather than interpolated into one: a file name is free to contain characters
		/// that would otherwise close it (a quote is a legal file name character on unix-like systems).
		/// </remarks>
		private string FileUriLiteral => SymbolDisplay.FormatLiteral(FileUri, quote: true);

		/// <summary>
		/// The URI of a location in the current file, as a C# string literal.
		/// </summary>
		private string GetSourceLocationLiteral(IXamlLocation location)
			=> SymbolDisplay.FormatLiteral($"{FileUri}#L{location.LineNumber}:{location.LinePosition}", quote: true);

		private (string bindingsInterfaceName, string bindingsClassName) GetBindingsTypeNames(string className)
			=> ($"I{className}_Bindings", $"{className}_Bindings");

		private void BuildCompiledBindingsInitializer(IIndentedStringBuilder writer, INamedTypeSymbol controlBaseType)
		{
			TryAnnotateWithGeneratorSource(writer);

			EnsureXClassName();

			var hasXBindExpressions = CurrentScope.XBindExpressions.Count != 0;
			var hasResourceExtensions = CurrentScope.Components.Any(c => HasMarkupExtensionNeedingComponent(c.XamlObject));
			var frameworkElementSymbol = Generation.FrameworkElementSymbol.Value;
			var isFrameworkElement =
				IsType(_xClassName.Symbol, frameworkElementSymbol)              // The current type may not have a base type as it is defined in XAML,
				|| IsType(controlBaseType, frameworkElementSymbol);    // so look at the control base type extracted from the XAML.

			var isWindow = IsWindow(controlBaseType);

			if (hasXBindExpressions || hasResourceExtensions || _isHotReloadEnabled)
			{
				var activator = $"new {GetBindingsTypeNames(_xClassName.ClassName).bindingsClassName}(this)";

				writer.AppendLineIndented($"Bindings = {activator};");
			}

			if ((isFrameworkElement || isWindow) && (hasXBindExpressions || hasResourceExtensions || _isHotReloadEnabled))
			{
				// Casting to FrameworkElement or Window is important to avoid issues when there
				// is a member named Loading or Activated that shadows the ones from FrameworkElement/Window
				string setupCallbackSignature;
				string? teardownCallbackSignature = null;
				if (isFrameworkElement)
				{
					setupCallbackSignature = "private void __UpdateBindingsAndResources(global::Microsoft.UI.Xaml.FrameworkElement s, object e)";
					writer.AppendLineIndented("((global::Microsoft.UI.Xaml.FrameworkElement)this).Loading += __UpdateBindingsAndResources;");

					if (hasXBindExpressions || _isHotReloadEnabled)
					{
						teardownCallbackSignature = "private void __StopTracking(object s, global::Microsoft.UI.Xaml.RoutedEventArgs e)";
						writer.AppendLineIndented("((global::Microsoft.UI.Xaml.FrameworkElement)this).Unloaded += __StopTracking;");
					}
				}
				else
				{
					setupCallbackSignature = "private void __UpdateBindingsAndResources(object s, global::Microsoft.UI.Xaml.WindowActivatedEventArgs e)";
					writer.AppendLineIndented("((global::Microsoft.UI.Xaml.Window)this).Activated += __UpdateBindingsAndResources;");
				}

				CurrentScope.RegisterMethod("__UpdateBindingsAndResources", (_, eventWriter) =>
				{
					using (eventWriter.BlockInvariant(setupCallbackSignature))
					{
						if (hasXBindExpressions)
						{
							eventWriter.AppendLineIndented("this.Bindings.Update();");
						}

						eventWriter.AppendLineIndented("this.Bindings.UpdateResources();");
					}
				});
				if (!string.IsNullOrEmpty(teardownCallbackSignature))
				{
					CurrentScope.RegisterMethod("__StopTracking", (_, eventWriter) =>
					{
						using (eventWriter.BlockInvariant(teardownCallbackSignature))
						{
							eventWriter.AppendLineIndented("this.Bindings.StopTracking();");
						}
					});
				}
			}
		}

		private void BuildCompiledBindingsInitializerForTemplate(IIndentedStringBuilder writer)
		{
			TryAnnotateWithGeneratorSource(writer);
			var hasResourceExtensions = CurrentScope.HasTrackedComponents
				|| CurrentScope.Components.Any(c => HasMarkupExtensionNeedingComponent(c.XamlObject));

			if (hasResourceExtensions)
			{
				using (writer.BlockInvariant($"if (__rootInstance is FrameworkElement __fe)"))
				{
					writer.AppendLineIndented("__fe.Loading += __UpdateBindingsAndResources;");
					writer.AppendLineIndented("__fe.Unloaded += __StopTracking;");

					CurrentScope.RegisterMethod("__UpdateBindingsAndResources", (_, eventWriter) =>
					{
						if (CurrentScope.HasTrackedComponents)
						{
							eventWriter.AppendLineIndented($"private global::System.Collections.Generic.List<global::Microsoft.UI.Xaml.DependencyObject> {TrackedComponentsField};");
						}

						using (writer.BlockInvariant("private void __UpdateBindingsAndResources(global::Microsoft.UI.Xaml.FrameworkElement s, object e)"))
						{
							BuildComponentResourceBindingUpdates(eventWriter);
							if (CurrentScope.HasTrackedComponents)
							{
								eventWriter.AppendLineIndented($"{GlobalPrefix}Uno.UI.Helpers.MarkupHelper.UpdateResourceBindings({TrackedComponentsField});");
							}
							BuildXBindApply(eventWriter);
							BuildxBindEventHandlerInitializers(eventWriter, CurrentScope.xBindEventsHandlers);
						}
					});
					CurrentScope.RegisterMethod("__StopTracking", (_, eventWriter) =>
					{
						using (writer.BlockInvariant("private void __StopTracking(object s, global::Microsoft.UI.Xaml.RoutedEventArgs e)"))
						{
							BuildXBindSuspend(eventWriter);
						}
					});
				}
			}
		}

		private void BuildxBindEventHandlerInitializers(IIndentedStringBuilder writer, List<XBindEventInitializerDefinition> xBindEventsHandlers, string prefix = "")
		{
			foreach (var xBindEventHandler in xBindEventsHandlers)
			{
				writer.AppendLineIndented($"{prefix}{xBindEventHandler.MethodName}(true);");
			}
		}

		private void BuildxBindEventHandlerUnInitializers(IIndentedStringBuilder writer, List<XBindEventInitializerDefinition> xBindEventsHandlers, string prefix = "")
		{
			foreach (var xBindEventHandler in xBindEventsHandlers)
			{
				writer.AppendLineIndented($"{prefix}{xBindEventHandler.MethodName}(false);");
			}
		}

		private void BuildComponentResourceBindingUpdates(IIndentedStringBuilder writer, string prefix = "")
		{
			for (var i = 0; i < CurrentScope.Components.Count; i++)
			{
				var component = CurrentScope.Components[i];

				if (HasMarkupExtensionNeedingComponent(component.XamlObject) && IsDependencyObject(component.XamlObject))
				{
					var contextProvider = component.ResourceContext is { } context
						? $"resourceContextProvider: {prefix}{context.MemberName}"
						: "";

					writer.AppendLineIndented($"{prefix}{component.MemberName}.UpdateResourceBindings({contextProvider});");
				}
			}
		}

		private void BuildXBindApply(IIndentedStringBuilder writer, string prefix = "")
		{
			for (var i = 0; i < CurrentScope.Components.Count; i++)
			{
				var component = CurrentScope.Components[i];

				if (HasXBindMarkupExtension(component.XamlObject))
				{
					var isDO = IsDependencyObject(component.XamlObject);
					var wrap = !isDO ? ".GetDependencyObjectForXBind()" : "";

					writer.AppendLineIndented($"{prefix}{component.MemberName}{wrap}.ApplyXBind();");
				}
			}
		}

		private void BuildXBindSuspend(IIndentedStringBuilder writer, string prefix = "")
		{
			for (var i = 0; i < CurrentScope.Components.Count; i++)
			{
				var component = CurrentScope.Components[i];

				if (HasXBindMarkupExtension(component.XamlObject))
				{
					var isDO = IsDependencyObject(component.XamlObject);
					var wrap = !isDO ? ".GetDependencyObjectForXBind()" : "";

					writer.AppendLineIndented($"{prefix}{component.MemberName}{wrap}.SuspendXBind();");
				}
			}
		}

		private void BuildComponentFields(IIndentedStringBuilder writer)
		{
			foreach (var current in CurrentScope.Components.OrderBy(c => c.MemberName, StringComparer.Ordinal))
			{
				var componentName = current.MemberName;
				var typeName = GetType(current.XamlObject.Type).GetFullyQualifiedTypeIncludingGlobal();
				var isWeak = current.IsWeakReference ? "true" : "false";

				if (_isHotReloadEnabled)
				{
					// We use a property for HR so we can remove them without causing rude edit.
					// We also avoid property initializer as they are known to cause issue with HR: https://github.com/dotnet/roslyn/issues/79320
					writer.AppendMultiLineIndented($$"""
						private global::Microsoft.UI.Xaml.Markup.ComponentHolder {{componentName}}_HolderBackingPseudoField { get; set; }
						private global::Microsoft.UI.Xaml.Markup.ComponentHolder {{componentName}}_Holder
						{
							get => {{componentName}}_HolderBackingPseudoField ??= new global::Microsoft.UI.Xaml.Markup.ComponentHolder(isWeak: {{isWeak}});
						}
						private {{typeName}} {{componentName}}
						{
							get => ({{typeName}}){{componentName}}_Holder.Instance;
							set => {{componentName}}_Holder.Instance = value;
						}
						
					""");
				}
				else
				{
					writer.AppendMultiLineIndented($$"""
						private global::Microsoft.UI.Xaml.Markup.ComponentHolder {{componentName}}_Holder = new global::Microsoft.UI.Xaml.Markup.ComponentHolder(isWeak: {{isWeak}});
						private {{typeName}} {{componentName}}
						{
							get => ({{typeName}}){{componentName}}_Holder.Instance;
							set => {{componentName}}_Holder.Instance = value;
						}
						
						""");
				}
			}
		}

		private void BuildCompiledBindings(IIndentedStringBuilder writer)
		{
			EnsureXClassName();

			var hasXBindExpressions = CurrentScope.XBindExpressions.Count != 0;
			var hasResourceExtensions = CurrentScope.Components.Any(c => HasMarkupExtensionNeedingComponent(c.XamlObject));

			if (hasXBindExpressions || hasResourceExtensions || _isHotReloadEnabled) // We forcefully generate the bindings class for HR to avoids rude edit
			{
				var (bindingsInterfaceName, bindingsClassName) = GetBindingsTypeNames(_xClassName.ClassName);

				using (writer.BlockInvariant($"private interface {bindingsInterfaceName}"))
				{
					writer.AppendLineIndented("void Initialize();");
					writer.AppendLineIndented("void Update();");
					writer.AppendLineIndented("void UpdateResources();");
					writer.AppendLineIndented("void StopTracking();");
					writer.AppendLineIndented("void NotifyXLoad(string name);");
				}

				writer.AppendLineIndented($"#pragma warning disable 0169 //  Suppress unused field warning in case Bindings is not used.");
				writer.AppendLineIndented($"private {bindingsInterfaceName} Bindings;");
				writer.AppendLineIndented($"#pragma warning restore 0169");

				AnalyzerSuppressionsGenerator.GenerateTrimExclusions(writer);
				writer.AppendLineIndented($"[global::System.Diagnostics.DebuggerNonUserCodeAttribute()]");
				using (writer.BlockInvariant($"private class {bindingsClassName} : {bindingsInterfaceName}"))
				{
					writer.AppendLineInvariantIndented("{0}", $"private {_xClassName} Owner {{ get; set; }}");

					using (writer.BlockInvariant($"public {bindingsClassName}({_xClassName} owner)"))
					{
						writer.AppendLineIndented($"Owner = owner;");
					}

					using (writer.BlockInvariant($"void {bindingsInterfaceName}.NotifyXLoad(string name)"))
					{
						var xLoadNames = new HashSet<string>();
						for (var i = 0; i < CurrentScope.Components.Count; i++)
						{
							var component = CurrentScope.Components[i];
							var isXLoad = false;
							string? xName = null;
							foreach (var member in component.XamlObject.Members)
							{
								if (IsXLoadMember(member))
								{
									isXLoad = true;
								}

								if (member.Member.Name == "Name" &&
									member.Member.PreferredXamlNamespace == XamlConstants.XamlXmlNamespace)
								{
									xName = member.Value as string;
								}
							}

							if (isXLoad && xName is not null)
							{
								xLoadNames.Add(xName);
							}
						}

						foreach (var xLoadName in xLoadNames)
						{
							var componentsWithXBindReferencingLazyElement = new HashSet<string>();
							using (writer.BlockInvariant($"if (name == \"{xLoadName}\")"))
							{
								for (var i = 0; i < CurrentScope.Components.Count; i++)
								{
									var component = CurrentScope.Components[i];
									foreach (var member in component.XamlObject.Members)
									{
										foreach (var xamlObject in member.Objects)
										{
											if (xamlObject.Type.Name == "Bind")
											{
												var xbindPath = XBindExpressionParser.RestoreSinglePath(xamlObject.Members?.FirstOrDefault()?.Value as string);
												if (!string.IsNullOrEmpty(xbindPath))
												{
													var firstPart = xbindPath;
													var indexOfDot = xbindPath!.IndexOf('.');
													if (indexOfDot > -1)
													{
														firstPart = xbindPath.Substring(0, indexOfDot);
														if (firstPart == xLoadName && componentsWithXBindReferencingLazyElement.Add(xLoadName))
														{
															writer.AppendLineIndented($"Owner.{component.MemberName}.ApplyXBind();");
														}
													}
												}
											}
										}
									}
								}
							}
						}
					}
					using (writer.BlockInvariant($"void {bindingsInterfaceName}.Initialize()")) { }
					using (writer.BlockInvariant($"void {bindingsInterfaceName}.Update()"))
					{
						writer.AppendLineIndented($"var owner = Owner;");

						BuildXBindApply(writer, "owner.");
						BuildxBindEventHandlerInitializers(writer, CurrentScope.xBindEventsHandlers, "owner.");
					}
					using (writer.BlockInvariant($"void {bindingsInterfaceName}.UpdateResources()"))
					{
						writer.AppendLineIndented($"var owner = Owner;");

						BuildComponentResourceBindingUpdates(writer, "owner.");
					}
					using (writer.BlockInvariant($"void {bindingsInterfaceName}.StopTracking()"))
					{
						writer.AppendLineIndented($"var owner = Owner;");

						BuildXBindSuspend(writer, "owner.");
					}
				}
			}
		}

		/// <summary>
		/// Processes a top-level ResourceDictionary declaration.
		/// </summary>
		private void BuildTopLevelResourceDictionary(IIndentedStringBuilder writer, XamlObjectDefinition topLevelControl)
		{
			TryAnnotateWithGeneratorSource(writer);

			using (Scope(null, Path.GetFileNameWithoutExtension(_fileDefinition.FilePath).Replace(".", "_") + "RD"))
			{
				using (writer.BlockInvariant("namespace {0}", _defaultNamespace))
				{
					AnalyzerSuppressionsGenerator.GenerateTrimExclusions(writer);

					using (writer.BlockInvariant("public sealed partial class GlobalStaticResources"))
					{
						BuildBaseUri(writer);

						IDisposable WrapSingleton()
						{
							writer.AppendLineIndented("// This non-static inner class is a means of reducing size of AOT compilations by avoiding many accesses to static members from a static callsite, which adds costly class initializer checks each time.");

							if (_isHotReloadEnabled)
							{
								// Create a public member to avoid having to remove all unused member warnings
								// The member is a method to avoid this error: error ENC0011: Updating the initializer of const field requires restarting the application.
								writer.AppendLineIndented("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
								writer.AppendLineIndented($"internal string __{_fileDefinition.UniqueID}_checksum() => \"{_fileDefinition.Checksum}\";");

								writer.AppendLineIndented("[global::System.Runtime.CompilerServices.CreateNewOnMetadataUpdate]");
							}

							var block = writer.BlockInvariant("internal sealed class {0} : {1}", SingletonClassName, DictionaryProviderInterfaceName);
							_isInSingletonInstance = true;
							return new DisposableAction(() =>
							{
								block.Dispose();
								_isInSingletonInstance = false;
							});
						}

						var hasDefaultStyles = false;
						using (WrapSingleton())
						{
							// Build singleton
							writer.AppendLineInvariantIndented("private static global::Microsoft.UI.Xaml.NameScope __nameScope = new global::Microsoft.UI.Xaml.NameScope();");
							writer.AppendLineInvariantIndented("private static {0} __that;", DictionaryProviderInterfaceName);
							using (writer.BlockInvariant("internal static {0} Instance", DictionaryProviderInterfaceName))
							{
								using (writer.BlockInvariant("get"))
								{
									using (writer.BlockInvariant("if (__that == null)"))
									{
										var activator = $"new {SingletonClassName}()";

										writer.AppendLineInvariantIndented($"__that = {activator};");
									}
									writer.AppendLine();
									writer.AppendLineIndented("return __that;");
								}
							}
							writer.AppendLine();
							writer.AppendLineInvariantIndented("private readonly {0} {1};", XamlCodeGeneration.ParseContextPropertyType, XamlCodeGeneration.ParseContextPropertyName);
							writer.AppendLineInvariantIndented("internal static {0} {1}() => (({2})Instance).{3};", XamlCodeGeneration.ParseContextPropertyType, XamlCodeGeneration.ParseContextGetterMethod, SingletonClassName, XamlCodeGeneration.ParseContextPropertyName);
							writer.AppendLine();

							// Constructor
							using (writer.BlockInvariant("public {0}()", SingletonClassName))
							{
								var outerProperty = "{0}{1}.GlobalStaticResources.{2}".InvariantCultureFormat(
									GlobalPrefix,
									_defaultNamespace,
									XamlCodeGeneration.ParseContextPropertyName
								);
								writer.AppendLineInvariantIndented("{0} = {1};", XamlCodeGeneration.ParseContextPropertyName, outerProperty);
							}
							writer.AppendLine();

							// Build initializer methods for resource retrieval
							var initializers = BuildTopLevelResourceDictionaryInitializers(writer, topLevelControl);

							var themeDictionaryMember = topLevelControl.Members.FirstOrDefault(m => m.Member.Name == "ThemeDictionaries");
							foreach (var dict in (themeDictionaryMember?.Objects).Safe())
							{
								initializers.AddRange(BuildTopLevelResourceDictionaryInitializers(writer, dict));
							}

							TryAnnotateWithGeneratorSource(writer, suffix: "DictionaryProperty");
							writer.AppendLineInvariantIndented("private global::Microsoft.UI.Xaml.ResourceDictionary _{0}_ResourceDictionary;", _fileUniqueId);
							writer.AppendLine();
							using (writer.BlockInvariant("internal global::Microsoft.UI.Xaml.ResourceDictionary {0}_ResourceDictionary", _fileUniqueId))
							{
								using (writer.BlockInvariant("get"))
								{
									using (writer.BlockInvariant("if (_{0}_ResourceDictionary == null)", _fileUniqueId))
									{
										var implicitContentMember = FindImplicitContentMember(topLevelControl);
										var mergedDictionariesMember = topLevelControl.Members.FirstOrDefault(m => m.Member.Name == "MergedDictionaries");
										var themeDictionariesMember = topLevelControl.Members.FirstOrDefault(m => m.Member.Name == "ThemeDictionaries");
										var resourceCount = implicitContentMember?.Objects?.Count ?? 0;
										var dictVarId = $"_{_fileUniqueId}_ResourceDictionary";
										var url = _globalStaticResourcesMap.GetSourceLink(_fileDefinition);

										// The CreateWithCapacity fast path always instantiates the base ResourceDictionary type,
										// so it must not be used when the top-level element is a typed ResourceDictionary subclass —
										// those still need to go through InitializeAndBuildResourceDictionary -> BuildTypedResourceDictionary
										// to instantiate the correct derived type and apply its literal properties.
										if (resourceCount > 0 && !IsResourceDictionarySubclass(topLevelControl.Type))
										{
											// Use the factory method to pre-size the backing dictionary, avoiding resize operations
											// as the item count is statically known at code generation time.
											writer.AppendLineInvariantIndented("{0} = global::Microsoft.UI.Xaml.ResourceDictionary.CreateWithCapacity({1});", dictVarId, resourceCount);
											if (HasIsParsing(FindType(topLevelControl.Type)))
											{
												writer.AppendLineInvariantIndented("{0}.IsParsing = true;", dictVarId);
											}
											if (_isUnoAssembly)
											{
												writer.AppendLineInvariantIndented("{0}.IsSystemDictionary = true;", dictVarId);
											}
											TrySetOriginalSourceLocation(writer, dictVarId, topLevelControl);
											BuildMergedDictionaries(writer, mergedDictionariesMember, isInInitializer: false, dictIdentifier: dictVarId);
											BuildThemeDictionaries(writer, themeDictionariesMember, isInInitializer: false, dictIdentifier: dictVarId);
											BuildResourceDictionary(writer, implicitContentMember, isInInitializer: false, dictIdentifier: dictVarId, initializers: initializers);
										}
										else
										{
											writer.AppendLineInvariantIndented("{0} = ", dictVarId);
											InitializeAndBuildResourceDictionary(writer, topLevelControl, setIsParsing: true, initializers);
											writer.AppendLineIndented(";");
										}

										writer.AppendLineInvariantIndented("{0}.Source = new global::System.Uri(\"{1}{2}\");", dictVarId, XamlFilePathHelper.MsResourceFilesPrefix, url);
										writer.AppendLineInvariantIndented("{0}.CreationComplete();", dictVarId);
									}

									writer.AppendLineInvariantIndented("return _{0}_ResourceDictionary;", _fileUniqueId);
								}
							}

							hasDefaultStyles = BuildDefaultStylesRegistration(writer, FindImplicitContentMember(topLevelControl));

							writer.AppendLine();
							writer.AppendLineInvariantIndented("global::Microsoft.UI.Xaml.ResourceDictionary {0}.GetResourceDictionary() => {1}_ResourceDictionary;", DictionaryProviderInterfaceName, _fileUniqueId);

							BuildMethods(writer);
						}
						writer.AppendLine();
						writer.AppendLineInvariantIndented("internal static global::Microsoft.UI.Xaml.ResourceDictionary {0}_ResourceDictionary => {1}.Instance.GetResourceDictionary();", _fileUniqueId, SingletonClassName);
						if (hasDefaultStyles)
						{
							writer.AppendLineInvariantIndented("static partial void RegisterDefaultStyles_{0}() => {1}.RegisterDefaultStyles_{0}();", _fileUniqueId, SingletonClassName);
						}

						BuildXBindTryGetDeclarations(writer);
					}
				}

				BuildChildSubclasses(writer, isTopLevel: true);
			}
		}

		/// <summary>
		///Build initializers for the current ResourceDictionary.
		/// </summary>
		/// <param name="writer">The writer to use</param>
		/// <param name="dictionaryObject">The <see cref="XamlObjectDefinition"/> associated with the dictionary.</param>
		private IDictionary<XamlObjectDefinition, string> BuildTopLevelResourceDictionaryInitializers(IIndentedStringBuilder writer, XamlObjectDefinition dictionaryObject)
		{
			TryAnnotateWithGeneratorSource(writer);
			var resourcesRoot = FindImplicitContentMember(dictionaryObject);
			var theme = GetDictionaryResourceKey(dictionaryObject);
			var resources = (resourcesRoot?.Objects).Safe();
			var initializers = new Dictionary<XamlObjectDefinition, string>();

			// Pre-populate initializer names (though this is probably no longer necessary...?)
			var index = _dictionaryPropertyIndex;
			foreach (var resource in resources)
			{
				var key = GetDictionaryResourceKey(resource);

				if (key == null)
				{
					continue;
				}

				index++;
				var propertyName = GetInitializerNameForResourceKey(index);
				if (_topLevelQualifiedKeys.ContainsKey((theme, key)))
				{
					throw new XamlGenerationException($"Dictionary item '{resource.Type?.Name}' has duplicate key '{key}' {(theme != null ? $"in theme '{theme}'" : "")}", resource);
				}
				var isStaticResourceAlias = resource.Type.Name == "StaticResource";
				if (!isStaticResourceAlias)
				{
					_topLevelQualifiedKeys[(theme, key)] = propertyName;
				}
			}

			var former = _themeDictionaryCurrentlyBuilding; //Will 99% of the time be null. (Mainly this is half-heartedly trying to support funky usage of recursive merged dictionaries.)
			_themeDictionaryCurrentlyBuilding = theme;
			foreach (var resource in resources)
			{
				var key = GetDictionaryResourceKey(resource);

				if (key == null)
				{
					continue;
				}

				_dictionaryPropertyIndex++;
				var isStaticResourceAlias = resource.Type.Name == "StaticResource";
				if (isStaticResourceAlias)
				{
					writer.AppendLineInvariantIndented("// Skipping initializer {0} for {1} {2} - StaticResource ResourceKey aliases are added directly to dictionary", _dictionaryPropertyIndex, key, theme);
				}
				else if (!ShouldLazyInitializeResource(resource))
				{
					writer.AppendLineInvariantIndented("// Skipping initializer {0} for {1} {2} - Literal declaration, will be eagerly materialized and added to the dictionary", _dictionaryPropertyIndex, key, theme);
				}
				else
				{
					var initializerName = GetInitializerNameForResourceKey(_dictionaryPropertyIndex);
					if (_topLevelQualifiedKeys[(theme, key)] != initializerName)
					{
						throw new XamlGenerationException($"Method name was not created correctly for '{key}' (theme='{theme}')", resource);
					}
					writer.AppendLineInvariantIndented("// Method for resource {0} {1}", key, theme != null ? "in theme {0}".InvariantCultureFormat(theme) : "");
					var singleTimeInitializer = BuildSingleTimeInitializer(writer, initializerName, () => BuildChild(writer, resourcesRoot, resource));
					initializers[resource] = singleTimeInitializer;
				}
			}
			_themeDictionaryCurrentlyBuilding = former;

			return initializers;
		}

		/// <summary>
		/// Build StaticResource alias inside a ResourceDictionary.
		/// </summary>
		private void BuildStaticResourceResourceKeyReference(IIndentedStringBuilder writer, XamlObjectDefinition resourceDefinition)
		{
			TryAnnotateWithGeneratorSource(writer);
			var targetKey = resourceDefinition.Members.FirstOrDefault(m => m.Member.Name == "ResourceKey")?.Value as string;

			writer.AppendLineInvariantIndented("global::Uno.UI.ResourceResolverSingleton.Instance.ResolveStaticResourceAlias(\"{0}\", {1})", targetKey, ParseContextPropertyAccess);
		}

		/// <summary>
		/// Get name to use for initializer associated with a resource.
		/// </summary>
		/// <param name="index">An index associated with the property.</param>
		/// <remarks>
		/// We don't use the unqualified resource key because there may be multiple dictionary definitions (merged dictionaries, themed
		/// dictionaries) in the same switch block, and it's possible (probable actually, in the case of theme dictionaries) to have
		/// duplicate resource keys.
		/// </remarks>
		private string GetInitializerNameForResourceKey(int index)
		{
			return $"Get_{index}";
		}

		/// <summary>
		/// Get the dictionary key set on a Xaml object, if any. This may be defined by x:Key or alternately x:Name.
		/// </summary>
		private string? GetDictionaryResourceKey(XamlObjectDefinition resource) => GetDictionaryResourceKey(resource, out var _);

		private string? GetDictionaryResourceKey(XamlObjectDefinition resource, out string? name)
			=> GetExplicitDictionaryResourceKey(resource, out name)
			?? GetImplicitDictionaryResourceKey(resource);


		/// <summary>
		/// Get the dictionary key set on a Xaml object, if any. This may be defined by x:Key or alternately x:Name.
		/// </summary>
		/// <param name="resource">The Xaml object.</param>
		/// <param name="name">The x:Name defined on the object, if any, returned as an out parameter.</param>
		/// <returns>The key to use if one is defined, otherwise null.</returns>
		private static string? GetExplicitDictionaryResourceKey(XamlObjectDefinition resource, out string? name)
		{
			var keyDef = resource.Members.FirstOrDefault(m => m.Member.Name == "Key");
			var nameDef = resource.Members.FirstOrDefault(m => m.Member.Name == "Name");
			name = nameDef?.Value?.ToString();
			var key = keyDef?.Value?.ToString() ?? name;
			return key;
		}

		/// <summary>
		/// Get the implicit key for a dictionary resource, if any.
		///
		/// An implicit key is the TargetType of a Style resource.
		/// </summary>
		private string? GetImplicitDictionaryResourceKey(XamlObjectDefinition resource)
		{
			if (resource.Type.Name == "Style"
				&& resource.Members.FirstOrDefault(m => m.Member.Name == "TargetType")?.Value is string targetTypeName)
			{
				var targetType = GetType(targetTypeName);
				return "typeof({0})".InvariantCultureFormat(targetType.GetFullyQualifiedTypeIncludingGlobal());
			}

			return null;
		}

		/// <summary>
		/// Builds registrations for the default styles defined in this ResourceDictionary.
		///
		/// Note: if we're currently building an app, these registrations will never actually be called (the styles will be treated as implicit styles
		/// instead).
		/// </summary>
		private bool BuildDefaultStylesRegistration(IIndentedStringBuilder writer, XamlMemberDefinition? resourcesRoot)
		{
			TryAnnotateWithGeneratorSource(writer);
			var stylesCandidates = resourcesRoot?.Objects.Where(o => o.Type.Name == "Style" && GetExplicitDictionaryResourceKey(o, out var _) == null);
			if (stylesCandidates?.None() ?? true)
			{
				return false;
			}

			writer.AppendLine();

			writer.AppendLineIndented("[global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage(\"Trimming\", \"IL2075\")]");
			using (writer.BlockInvariant("public static void RegisterDefaultStyles_{0}()", _fileUniqueId))
			{
				if (_isHotReloadEnabled)
				{
					writer.AppendLineInvariantIndented("var instance = Instance;");
					using (writer.BlockInvariant("if (instance is {0} original)", SingletonClassName))
					{
						writer.AppendLineInvariantIndented("original.RegisterDefaultStyles_{1}_Core();", SingletonClassName, _fileUniqueId);
					}
					using (writer.BlockInvariant("else"))
					{
						writer.AppendLineInvariantIndented("instance?.GetType()?.GetMethod(\"RegisterDefaultStyles_{0}_Core\", global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.NonPublic)?.Invoke(instance, null);", _fileUniqueId);
					}
				}
				else
				{
					writer.AppendLineInvariantIndented("(({0})Instance).RegisterDefaultStyles_{1}_Core();", SingletonClassName, _fileUniqueId);
				}
			}

			using (writer.BlockInvariant("private void RegisterDefaultStyles_{0}_Core()", _fileUniqueId))
			{
				foreach (var style in stylesCandidates)
				{
					var targetTypeMember = style.Members.FirstOrDefault(m => m.Member.Name == "TargetType");
					if (!(targetTypeMember?.Value is string targetTypeName))
					{
						continue;
					}

					var targetType = GetType(targetTypeName);
					var implicitKey = GetImplicitDictionaryResourceKey(style);
					if (SymbolEqualityComparer.Default.Equals(targetType.ContainingAssembly, _metadataHelper.Compilation.Assembly))
					{
						using (TrySingleLineIfForLinkerHint(writer, style))
						{
							writer.AppendLineInvariantIndented("global::Microsoft.UI.Xaml.Style.RegisterDefaultStyleForType({0}, {1});",
										implicitKey,
										SingletonInstanceAccess
									);
						}
					}
					else
					{
						writer.AppendLineInvariantIndented("// Skipping style registration for {0} because the type is defined in assembly {1}", implicitKey, targetType.ContainingAssembly.Name);
					}
				}
			}

			return true;
		}

		/// <summary>
		/// Initialize a new ResourceDictionary instance and populate its items and properties.
		/// </summary>
		private void InitializeAndBuildResourceDictionary(IIndentedStringBuilder writer, XamlObjectDefinition topLevelControl, bool setIsParsing, IDictionary<XamlObjectDefinition, string>? initializers = default)
		{
			TryAnnotateWithGeneratorSource(writer);

			if (IsResourceDictionarySubclass(topLevelControl.Type))
			{
				BuildTypedResourceDictionary(writer, topLevelControl);
			}
			else
			{
				using (writer.BlockInvariant("new global::Microsoft.UI.Xaml.ResourceDictionary"))
				{
					if (setIsParsing)
					{
						TrySetParsing(writer, FindType(topLevelControl.Type), isInitializer: true);
					}
					if (_isUnoAssembly)
					{
						writer.AppendLineIndented("IsSystemDictionary = true,");
					}
					BuildMergedDictionaries(writer, topLevelControl.Members.FirstOrDefault(m => m.Member.Name == "MergedDictionaries"), isInInitializer: true);
					BuildThemeDictionaries(writer, topLevelControl.Members.FirstOrDefault(m => m.Member.Name == "ThemeDictionaries"), isInInitializer: true);
					BuildResourceDictionary(writer, FindImplicitContentMember(topLevelControl), isInInitializer: true, initializers: initializers);
				}

				if (_isHotReloadEnabled)
				{
					// The dictionary is created in an expression context, so the location is stamped
					// through an apply block, as for Style and the templates.
					using var applyWriter = CreateApplyBlock(writer, topLevelControl);
					TrySetOriginalSourceLocation(applyWriter, applyWriter.AppliedParameterName, topLevelControl);
				}
			}
		}

		private void BuildTypedResourceDictionary(IIndentedStringBuilder writer, XamlObjectDefinition topLevelControl)
		{
			var type = GetType(topLevelControl.Type);

			using (writer.BlockInvariant("new /* typed resource dictionary */ {0}()", type.GetFullyQualifiedTypeIncludingGlobal()))
			{
				BuildLiteralProperties(writer, topLevelControl);
			}

			if (_isHotReloadEnabled)
			{
				// A dictionary generated from an x:Class file stamps its own declaration site in the
				// InitializeComponent its constructor just ran, and that one wins. A dictionary defined in
				// code (a theme dictionary of a library, for instance) has none, and this declaration is
				// the only source location it can be given.
				using var applyWriter = CreateApplyBlock(writer, topLevelControl);
				TrySetOriginalSourceLocation(applyWriter, applyWriter.AppliedParameterName, topLevelControl, preserveExisting: true);
			}
		}

		/// <summary>
		/// Build backing class from a top-level ResourceDictionary. This is only applied if the 'x:Class' attribute is set.
		/// </summary>
		private void BuildResourceDictionaryBackingClass(IIndentedStringBuilder writer, XamlObjectDefinition topLevelControl)
		{
			TryAnnotateWithGeneratorSource(writer);
			var className = FindClassName(topLevelControl);

			if (className?.Namespace != null)
			{
				var controlBaseType = GetType(topLevelControl.Type);

				using (writer.BlockInvariant("namespace {0}", className.Namespace))
				{
					if (_isHotReloadEnabled)
					{
						writer.AppendLineIndented("[global::System.Runtime.CompilerServices.CreateNewOnMetadataUpdate]");
					}

					using (writer.BlockInvariant("public sealed partial class {0} : {1}", className.ClassName, controlBaseType.GetFullyQualifiedTypeIncludingGlobal()))
					{
						BuildBaseUri(writer);

						using (Scope(className.Namespace, className.ClassName!))
						{
							using (writer.BlockInvariant("public void InitializeComponent()"))
							{
								if (_isHotReloadEnabled)
								{
									TrySetOriginalSourceLocation(writer, "this", topLevelControl);
								}

								BuildMergedDictionaries(writer, topLevelControl.Members.FirstOrDefault(m => m.Member.Name == "MergedDictionaries"), isInInitializer: false, dictIdentifier: "this");
								BuildThemeDictionaries(writer, topLevelControl.Members.FirstOrDefault(m => m.Member.Name == "ThemeDictionaries"), isInInitializer: false, dictIdentifier: "this");
								BuildResourceDictionary(writer, FindImplicitContentMember(topLevelControl), isInInitializer: false, dictIdentifier: "this");
							}

							writer.AppendLine();

							BuildMethods(writer);
							BuildChildSubclasses(writer);
							BuildXBindTryGetDeclarations(writer);
						}
					}
				}
			}
		}

		/// <summary>
		/// Build single initializer for resource retrieval
		/// </summary>
		private string BuildSingleTimeInitializer(IIndentedStringBuilder writer, string initializerName, Action propertyBodyBuilder)
		{
			TryAnnotateWithGeneratorSource(writer);
			using (ResourceOwnerScope())
			{
				AnalyzerSuppressionsGenerator.GenerateTrimExclusions(writer);
				writer.AppendLineIndented($"private object {initializerName}(object {CurrentResourceOwner}) =>");
				using (writer.Indent())
				{
					propertyBodyBuilder();
					writer.AppendLineIndented(";");
				}
				writer.AppendLine();
			}

			return initializerName;
		}

		private void BuildSourceLineInfo(IIndentedStringBuilder writer, XamlObjectDefinition definition)
		{
			TryAnnotateWithGeneratorSource(writer);
			writer.AppendLineInvariantIndented(
				"// Source {0} (Line {1}:{2})",
				_relativePath,
				definition.LineNumber,
				definition.LinePosition
			);
		}

		private void BuildNamedResources(
			IIndentedStringBuilder writer,
			IEnumerable<KeyValuePair<string, XamlObjectDefinition>> namedResources
		)
		{
			TryAnnotateWithGeneratorSource(writer);
			writer.AppendLine();
			if (namedResources.Any())
			{
				writer.AppendLineIndented($"// Force materialization of x:Name resources, which will assign them to named property field.");
				writer.AppendLineIndented("object _ = null;");
			}
			foreach (var namedResource in namedResources)
			{
				BuildSourceLineInfo(writer, namedResource.Value);

				writer.AppendLineInvariantIndented("Resources.TryGetValue(\"{0}\", out _);", namedResource.Key);
			}

			bool IsGenerateUpdateResourceBindings(KeyValuePair<string, XamlObjectDefinition> nr)
			{
				var type = GetType(nr.Value.Type);

				// Styles are handled differently for now, and there's no variable generated
				// for those entries. Skip the ApplyCompiledBindings for those. See
				// ImportResourceDictionary handling of x:Name for more details.
				if (SymbolEqualityComparer.Default.Equals(type, Generation.StyleSymbol.Value))
				{
					return false;
				}

				if (IsType(type, Generation.DependencyObjectSymbol.Value))
				{
					return true;
				}

				return false;
			}

			var resourcesTogenerateUpdateBindings = namedResources
				.Where(IsGenerateUpdateResourceBindings)
				.ToArray();

			if (resourcesTogenerateUpdateBindings.Length > 0)
			{
				writer.AppendLineIndented("Loading += __UpdateNamedResources;");

				CurrentScope.RegisterMethod("__UpdateNamedResources", (_, eventWriter) =>
				{
					using (eventWriter.BlockInvariant("private void __UpdateNamedResources(global::Microsoft.UI.Xaml.FrameworkElement s, object e)"))
					{
						foreach (var namedResource in resourcesTogenerateUpdateBindings)
						{
							var type = GetType(namedResource.Value.Type);

							eventWriter.AppendLineIndented($"{namedResource.Key}.UpdateResourceBindings();");
						}
					}
				});
			}
		}

		/// <summary>
		/// Is <paramref name="valueNode"/> the kind of thing that involves squiggly brackets?
		/// </summary>
		private bool HasMarkupExtension(XamlMemberDefinition? valueNode)
		{
			// Return false if the Owner is a custom markup extension. The owner is an element, so the
			// "Extension" suffix must not apply here — otherwise a control with a companion
			// "<Name>Extension" markup extension in the same namespace is misdetected as one and its
			// bindings are dropped (https://github.com/unoplatform/uno/issues/21992).
			if (valueNode == null || IsCustomMarkupExtensionType(valueNode.Owner?.Type, allowExtensionSuffix: false))
			{
				return false;
			}

			return valueNode
				.Objects
				.Any(o =>
					o.Type.Name == "StaticResource"
					|| o.Type.Name == "ThemeResource"
					|| o.Type.Name == "Binding"
					|| o.Type.Name == "Bind"
					|| o.Type.Name == "TemplateBinding"
					|| o.Type.Name == "CustomResource"
				);
		}

		/// <summary>
		/// Determines if the member definition as x:Name property
		/// </summary>
		/// <param name="m"></param>
		/// <returns></returns>
		private static bool HasXNameProperty(XamlMemberDefinition m)
			=> m.Member.Name == "Name" && m.Member.PreferredXamlNamespace == XamlConstants.XamlXmlNamespace;

		private bool HasCustomMarkupExtension(XamlMemberDefinition valueNode)
		{
			// Verify if a custom markup extension exists
			return valueNode
				.Objects
				.Any(o => IsCustomMarkupExtensionType(o.Type));
		}

		private bool HasBindingMarkupExtension(XamlMemberDefinition valueNode)
		{
			return valueNode
				.Objects
				.Any(o =>
					o.Type.Name == "Binding"
					|| o.Type.Name == "Bind"
					|| o.Type.Name == "TemplateBinding"
				);
		}

		private bool HasXBindMarkupExtension(XamlObjectDefinition objectDefinition)
			=> objectDefinition
				.Members
				.Any(o => o.Objects.Any(o => o.Type.Name == "Bind"));

		private bool HasMarkupExtensionNeedingComponent(XamlObjectDefinition objectDefinition)
			=> objectDefinition
				.Members
				.Any(o =>
					o.Objects.Any(o =>
						o.Type.Name == "Bind"
						|| o.Type.Name == "StaticResource"
						|| o.Type.Name == "ThemeResource"

						// Bindings with ElementName properties needs to be resolved during Loading.
						|| (o.Type.Name == "Binding" && o.Members.Any(m => m.Member.Name == "ElementName"))
					)
				)
			|| (
				objectDefinition.Type.Name == "ElementStub"
			);

		/// <summary>
		/// Does this node or any nested nodes have markup extensions?
		/// </summary>
		private bool HasDescendantsWithMarkupExtension(XamlObjectDefinition xamlObjectDefinition)
			=> HasDescendantsWith(xamlObjectDefinition, HasMarkupExtension);

		private bool HasDescendantsWithXName(XamlMemberDefinition memberDefinition)
			=> memberDefinition.Objects.Any(o => HasDescendantsWith(o, HasXNameProperty));

		private bool HasDescendantsWith(XamlObjectDefinition xamlObjectDefinition, Func<XamlMemberDefinition, bool> predicate)
		{
			foreach (var member in xamlObjectDefinition.Members)
			{
				if (predicate(member))
				{
					return true;
				}

				foreach (var obj in member.Objects)
				{
					if (HasDescendantsWith(obj, predicate))
					{
						return true;
					}
				}
			}

			foreach (var obj in xamlObjectDefinition.Objects)
			{
				if (HasDescendantsWith(obj, predicate))
				{
					return true;
				}
			}

			return false;
		}

		// Pass allowExtensionSuffix: false when resolving an element type (e.g. the owner of a member);
		// the "Extension" suffix fallback is only valid for markup-extension usages (`{local:Foo}`).
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private INamedTypeSymbol? GetMarkupExtensionType(XamlType? xamlType, bool allowExtensionSuffix = true)
		{
			if (xamlType == null)
			{
				return null;
			}

			var ns = GetTrimmedNamespace(xamlType.PreferredXamlNamespace); // No MarkupExtensions are defined in the framework, so we expect a user-defined namespace
			if (ns != xamlType.PreferredXamlNamespace)
			{
				// If GetTrimmedNamespace returned a different string, it's a "using:"-prefixed namespace.
				// In this case, we'll have `baseTypeString` as
				// the fully qualified type name.
				// In this case, we go through this code path as it's much more efficient than FindType.
				var baseTypeString = $"{ns}.{xamlType.Name}";

				if (allowExtensionSuffix)
				{
					// Try finding the type with "Extension" suffix first, then without
					return FindMarkupExtensionType(baseTypeString + "Extension") ?? FindMarkupExtensionType(baseTypeString);
				}

				return FindMarkupExtensionType(baseTypeString);
			}

			// When implicit XAML namespaces are enabled, mirror the element-type resolution
			// performed by SourceFindTypeByXamlType so that markup extensions declared via
			// [assembly: XmlnsDefinition]/[assembly: XmlnsPrefix] resolve through their URI.
			if (_enableImplicitXamlNamespaces)
			{
				var trimmedNamespace = xamlType.PreferredXamlNamespace.Split('?')[0];

				// Global URI (or no namespace) — search the globally registered CLR namespaces,
				// reporting ambiguity with the same UXAML0005 diagnostic used for elements.
				if (_globalClrNamespaces.Length > 0
					&& (trimmedNamespace == XamlConstants.PresentationXamlXmlNamespace || string.IsNullOrEmpty(trimmedNamespace)))
				{
					if (FindMarkupExtensionTypeInNamespacesWithAmbiguityCheck(xamlType.Name, _globalClrNamespaces, allowExtensionSuffix) is INamedTypeSymbol globalResult)
					{
						return globalResult;
					}
				}

				// XmlnsDefinition URI not otherwise known to the generator — resolve through the
				// CLR namespaces registered for that URI.
				if (_allXmlnsDefinitions != null
					&& !_knownNamespaces.ContainsKey(trimmedNamespace)
					&& _allXmlnsDefinitions.TryGetValue(trimmedNamespace, out var xmlnsDefNamespaces)
					&& FindMarkupExtensionTypeInNamespaces(xamlType.Name, xmlnsDefNamespaces, allowExtensionSuffix) is INamedTypeSymbol xmlnsDefResult)
				{
					return xmlnsDefResult;
				}
			}

			// It looks like FindType always returns null in this code path.
			// So, we avoid the costly call here.
			return null;
		}

		private INamedTypeSymbol? FindMarkupExtensionType(string fullTypeName)
		{
			return _metadataHelper.FindTypeByFullName(fullTypeName) is INamedTypeSymbol type && type.Is(Generation.MarkupExtensionSymbol.Value) ? type : null;
		}

		private INamedTypeSymbol? FindMarkupExtensionTypeInNamespaces(string name, string[] namespaces, bool allowExtensionSuffix = true)
		{
			foreach (var @namespace in namespaces)
			{
				if (allowExtensionSuffix && FindMarkupExtensionType($"{@namespace}.{name}Extension") is INamedTypeSymbol withSuffix)
				{
					return withSuffix;
				}

				if (FindMarkupExtensionType($"{@namespace}.{name}") is INamedTypeSymbol withoutSuffix)
				{
					return withoutSuffix;
				}
			}

			return null;
		}

		private INamedTypeSymbol? FindMarkupExtensionTypeInNamespacesWithAmbiguityCheck(string name, string[] namespaces, bool allowExtensionSuffix = true)
		{
			INamedTypeSymbol? firstMatch = null;
			string? firstNamespace = null;
			List<(string Namespace, INamedTypeSymbol Symbol)>? additionalMatches = null;

			foreach (var @namespace in namespaces)
			{
				var match = (allowExtensionSuffix ? FindMarkupExtensionType($"{@namespace}.{name}Extension") : null)
					?? FindMarkupExtensionType($"{@namespace}.{name}");

				if (match is not null)
				{
					if (firstMatch is null)
					{
						firstMatch = match;
						firstNamespace = @namespace;
					}
					else
					{
						additionalMatches ??= new();
						additionalMatches.Add((@namespace, match));
					}
				}
			}

			if (firstMatch is not null && additionalMatches is not null)
			{
				var allNamespaces = new[] { firstNamespace! }
					.Concat(additionalMatches.Select(m => m.Namespace));
				var namespacesText = string.Join(", ", allNamespaces.Select(n => $"'{n}'"));

				_generatorContext.ReportDiagnostic(
					Diagnostic.Create(
						XamlCodeGenerationDiagnostics.AmbiguousGlobalTypeRule,
						Location.None,
						$"The markup extension '{name}' was found in multiple global XAML namespaces: {namespacesText}. Use an explicit xmlns prefix to disambiguate."));

				return null;
			}

			return firstMatch;
		}

		private bool IsCustomMarkupExtensionType(XamlType? xamlType, bool allowExtensionSuffix = true) =>
			// Determine if the type is a custom markup extension
			GetMarkupExtensionType(xamlType, allowExtensionSuffix) != null;

		/// <summary>
		/// Determines if an object is a markup extension usage (e.g. <c>{local:ResourceString Name=Foo}</c>)
		/// rather than an element.
		/// </summary>
		/// <remarks>
		/// The "Extension" suffix is only considered when the name does not resolve to an element type, so a
		/// control with a companion "&lt;Name&gt;Extension" markup extension is not misdetected (#21992).
		/// </remarks>
		private bool IsMarkupExtensionObject(XamlObjectDefinition objectDefinition)
			=> FindType(objectDefinition.Type) is { } type
				? type.Is(Generation.MarkupExtensionSymbol.Value)
				: IsCustomMarkupExtensionType(objectDefinition.Type);

		private bool IsXamlTypeConverter(INamedTypeSymbol? symbol)
		{
			return symbol?.GetAttributes().Any(a => a.AttributeClass?.Equals(Generation.CreateFromStringAttributeSymbol.Value, SymbolEqualityComparer.Default) == true) == true;
		}

		private string BuildXamlTypeConverterLiteralValue(INamedTypeSymbol? symbol, string memberValue, bool includeQuotations, IXamlLocation location)
		{
			var attributeData = symbol.FindAttribute(Generation.CreateFromStringAttributeSymbol.Value);
			var targetMethod = attributeData?.NamedArguments.FirstOrDefault(kvp => kvp.Key == "MethodName").Value.Value?.ToString();

			if (targetMethod == null)
			{
				throw new XamlGenerationException($"Unable to find 'MethodName' property on '{symbol}'", location);
			}

			// Since the MethodName value can simply be the name of the method
			// without its full path, example: nameof(MyConversionMethod), we must
			// make sure to fully qualify the method name with its namespace
			var fullyQualifiedOwnerType = !targetMethod.Contains('.')
				? $"{symbol?.GetFullyQualifiedTypeIncludingGlobal()}.{targetMethod}"
				: GetGlobalizedTypeName(targetMethod);

			var literalValue = default(string);
			if (includeQuotations)
			{
				// Return a string that contains the code which calls the "conversion" function with the member value
				literalValue = "{0}(\"{1}\")".InvariantCultureFormat(fullyQualifiedOwnerType, memberValue);
			}
			else
			{
				// Return a string that contains the code which calls the "conversion" function with the member value.
				// By not including quotations, this allows us to use static resources instead of string values.
				literalValue = "{0}({1})".InvariantCultureFormat(fullyQualifiedOwnerType, memberValue);
			}

			TryAnnotateWithGeneratorSource(ref literalValue);
			return literalValue;
		}

		private XamlMemberDefinition? FindMember(XamlObjectDefinition xamlObjectDefinition, string memberName)
		{
			foreach (var member in xamlObjectDefinition.Members)
			{
				if (member.Member.Name == memberName)
				{
					return member;
				}
			}

			return null;
		}

		/// <summary>
		/// Finds the x:Name or Name of an element, skipping attached properties such as AutomationProperties.Name.
		/// </summary>
		private XamlMemberDefinition? FindNameMember(XamlObjectDefinition xamlObjectDefinition)
		{
			foreach (var member in xamlObjectDefinition.Members)
			{
				if (member.Member.Name == "Name" && !IsAttachedProperty(member))
				{
					return member;
				}
			}

			return null;
		}

		private XamlMemberDefinition? FindMember(XamlObjectDefinition xamlObjectDefinition, string memberName, string ns)
		{
			foreach (var member in xamlObjectDefinition.Members)
			{
				if (member.Member.Name == memberName && member.Member.PreferredXamlNamespace == ns)
				{
					return member;
				}
			}

			return null;
		}

		private XamlMemberDefinition GetMember(XamlObjectDefinition xamlObjectDefinition, string memberName)
		{
			var member = FindMember(xamlObjectDefinition, memberName);

			if (member == null)
			{
				throw new XamlGenerationException($"'{memberName}' is not defined on '{xamlObjectDefinition.Type.Name}'", xamlObjectDefinition);
			}

			return member;
		}

		private XClassName GetClassName(XamlObjectDefinition control)
		{
			var classMember = FindClassName(control);

			if (classMember == null)
			{
				throw new XamlGenerationException("Unable to find class name for toplevel control", control);
			}

			return classMember;
		}

		private XClassName? FindClassName(XamlObjectDefinition control)
		{
			var classMember = control.Members.FirstOrDefault(m => m.Member.Name == "Class");

			if (classMember?.Value != null)
			{
				var fullName = classMember.Value.ToString() ?? "";

				var index = fullName.LastIndexOf('.');

				return new(fullName.Substring(0, index), fullName.Substring(index + 1), _metadataHelper.FindTypeByFullName(fullName) as INamedTypeSymbol);
			}
			else
			{
				return null;
			}
		}

		internal static INamedTypeSymbol? FindClassSymbol(XamlObjectDefinition control, RoslynMetadataHelper metadataHelper)
		{
			var classMember = control.Members.FirstOrDefault(m => m.Member.Name == "Class");

			if (classMember?.Value != null)
			{
				var fullName = classMember.Value.ToString() ?? "";
				return metadataHelper.FindTypeByFullName(fullName) as INamedTypeSymbol;
			}
			else
			{
				return null;
			}
		}

		[MemberNotNull(nameof(_xClassName))]
		private void EnsureXClassName()
		{
			if (_xClassName == null)
			{
				throw new Exception("Unable to find x:Class on the top level element");
			}
		}

		private void BuildProperties(IIndentedStringBuilder writer, XamlObjectDefinition topLevelControl, bool isInline = true, string? closureName = null, bool useBase = false)
		{
			TryAnnotateWithGeneratorSource(writer);
			BuildSourceLineInfo(writer, topLevelControl);

			if (topLevelControl.Members.Count > 0)
			{
				var setterPrefix = string.IsNullOrWhiteSpace(closureName) ? string.Empty : closureName + ".";

				var implicitContentChild = FindImplicitContentMember(topLevelControl);

				if (implicitContentChild != null)
				{
					var topLevelControlSymbol = FindType(topLevelControl.Type);
					if (IsTextBlock(topLevelControlSymbol))
					{
						if (IsPropertyLocalized(topLevelControl, "Text"))
						{
							// A localized value is available. Ignore this implicit content as localized resources take precedence over XAML.
							return;
						}

						if (implicitContentChild.Objects.Count != 0)
						{
							using (writer.BlockInvariant("{0}Inlines = ", setterPrefix))
							{
								foreach (var child in implicitContentChild.Objects)
								{
									BuildChild(writer, implicitContentChild, child);
									writer.AppendLineIndented(",");
								}
							}
						}
						else if (implicitContentChild.Value != null)
						{
							var escapedString = DoubleEscape(implicitContentChild.Value.ToString());
							writer.AppendIndented($"{setterPrefix}Text = \"{escapedString}\"");
						}
					}
					else if (IsRun(topLevelControlSymbol))
					{
						if (IsPropertyLocalized(topLevelControl, "Text"))
						{
							// A localized value is available. Ignore this implicit content as localized resources take precedence over XAML.
							return;
						}

						if (implicitContentChild.Value != null)
						{
							var escapedString = DoubleEscape(implicitContentChild.Value.ToString());
							writer.AppendIndented($"{setterPrefix}Text = \"{escapedString}\"");
						}
					}
					else if (IsSpan(topLevelControlSymbol))
					{
						if (IsPropertyLocalized(topLevelControl, "Text"))
						{
							// A localized value is available. Ignore this implicit content as localized resources take precedence over XAML.
							return;
						}

						if (implicitContentChild.Objects.Count != 0)
						{
							using (writer.BlockInvariant("{0}Inlines = ", setterPrefix))
							{
								foreach (var child in implicitContentChild.Objects)
								{
									BuildChild(writer, implicitContentChild, child);
									writer.AppendLineIndented(",");
								}
							}
						}
						else if (implicitContentChild.Value != null)
						{
							using (writer.BlockInvariant("{0}Inlines = ", setterPrefix))
							{
								var escapedString = DoubleEscape(implicitContentChild.Value.ToString());
								writer.AppendIndented("new Run { Text = \"" + escapedString + "\" }");
							}
						}
					}
					else if (IsNativePage(topLevelControlSymbol))
					{
						if (implicitContentChild.Objects.Count > 0)
						{
							writer.AppendLineInvariantIndented("{0}Content = ", setterPrefix);

							BuildChild(writer, implicitContentChild, implicitContentChild.Objects.First());
						}
					}
					else if (IsBorder(topLevelControlSymbol))
					{
						if (implicitContentChild.Objects.Count > 0)
						{
							if (implicitContentChild.Objects.Count > 1)
							{
								throw new XamlGenerationException($"The type '{topLevelControl.Type.Name}' does not support multiple children", implicitContentChild.Objects[1]);
							}

							writer.AppendLineInvariantIndented("{0}Child = ", setterPrefix);

							var implicitContent = implicitContentChild.Objects.First();
							BuildChild(writer, implicitContentChild, implicitContent);
						}
					}
					else if (IsType(topLevelControlSymbol, Generation.SolidColorBrushSymbol.Value))
					{
						if (implicitContentChild.Value is string content && !content.IsNullOrWhiteSpace())
						{
							writer.AppendLineIndented($"{setterPrefix}Color = {BuildColor(content)}");
						}
					}
					// WinUI assigned ContentProperty syntax
					else if (
						(IsType(topLevelControlSymbol, Generation.RowDefinitionSymbol.Value) ||
							IsType(topLevelControlSymbol, Generation.ColumnDefinitionSymbol.Value)) &&
						implicitContentChild.Value is string content &&
						!content.IsNullOrWhiteSpace())
					{
						var propertyName = topLevelControl.Type.Name == "ColumnDefinition"
							? "Width"
							: "Height";

						writer.AppendLineInvariantIndented("{0} = {1}", propertyName, BuildGridLength(content));
					}
					else if (topLevelControlSymbol is not null && IsInitializableCollection(topLevelControl, topLevelControlSymbol))
					{
						if (IsDictionary(topLevelControlSymbol))
						{
							foreach (var child in implicitContentChild.Objects)
							{
								var keyDefinition = GetMember(child, "Key"); // Note: Key this out of writer.BlockInvariant to generate valid content in case of error
								using (writer.BlockInvariant(""))
								{
									writer.AppendLineIndented($"\"{keyDefinition.Value}\"");
									writer.AppendLineIndented(",");
									BuildChild(writer, implicitContentChild, child);
								}

								writer.AppendLineIndented(",");
							}
						}
						else
						{
							foreach (var child in implicitContentChild.Objects)
							{
								BuildChild(writer, implicitContentChild, child);
								writer.AppendLineIndented($", /* IsInitializableCollection {topLevelControlSymbol.GetFullyQualifiedTypeExcludingGlobal()} */");
							}
						}
					}
					else // General case for implicit content
					{
						if (topLevelControlSymbol != null)
						{
							var contentProperty = FindContentProperty(topLevelControlSymbol);

							if (contentProperty != null)
							{
								if (IsCollectionOrListType(contentProperty.Type as INamedTypeSymbol))
								{
									if (IsInitializableProperty(contentProperty))
									{
										string contentPropertyName = useBase ? $"base.{contentProperty.Name}" : contentProperty.Name;
										if (isInline)
										{
											using (writer.BlockInvariant($"{contentPropertyName} = "))
											{
												foreach (var child in implicitContentChild.Objects)
												{
													BuildChild(writer, implicitContentChild, child);
													writer.AppendLineIndented(",");
												}
											}

											// Other initializer members (e.g. from x:Uid) can follow the collection.
											writer.AppendLineIndented(",");
										}
										else
										{
											foreach (var inner in implicitContentChild.Objects)
											{
												writer.AppendIndented($"{contentPropertyName}.Add(");

												BuildChild(writer, implicitContentChild, inner);

												writer.AppendLineIndented(");");
											}
										}
									}
									else if (IsNewableProperty(contentProperty, out var newableTypeName))
									{
										// Explicitly instantiate the collection and set it using the content property
										if (implicitContentChild.Objects.Count == 1
											&& SymbolEqualityComparer.Default.Equals(contentProperty.Type, FindType(implicitContentChild.Objects[0].Type)))
										{
											writer.AppendIndented(contentProperty.Name + " = ");
											BuildChild(writer, implicitContentChild, implicitContentChild.Objects[0]);
											writer.AppendLineIndented(",");
										}
										else
										{
											using (writer.BlockInvariant("{0}{1} = new {2} ", setterPrefix, contentProperty.Name, newableTypeName))
											{
												foreach (var child in implicitContentChild.Objects)
												{
													BuildChild(writer, implicitContentChild, child);
													writer.AppendLineIndented(",");
												}
											}
										}
									}
									else if (GetKnownNewableListOrCollectionInterface(contentProperty.Type as INamedTypeSymbol, out newableTypeName))
									{
										using (writer.BlockInvariant("{0}{1} = new {2} ", setterPrefix, contentProperty.Name, newableTypeName))
										{
											foreach (var child in implicitContentChild.Objects)
											{
												BuildChild(writer, implicitContentChild, child);
												writer.AppendLineIndented(",");
											}
										}

										writer.AppendLineIndented(",");
									}
									else
									{
										throw new XamlGenerationException($"Unable to implicitly initialize collection for '{contentProperty.Name}'", topLevelControl);
									}
								}
								else if (IsLazyVisualStateManagerProperty(contentProperty) && !HasDescendantsWithXName(implicitContentChild))
								{
									writer.AppendLineIndented($"/* Lazy VisualStateManager property {contentProperty}*/");
								}
								else // Content is not a collection
								{
									var objectUid = GetObjectUid(topLevelControl);
									var isLocalized = objectUid != null &&
										IsLocalizablePropertyType(contentProperty.Type as INamedTypeSymbol) &&
										BuildLocalizedResourceValue(null, contentProperty.Name, objectUid) != null;

									if (implicitContentChild.Objects.Count > 0 &&
										// A localized value is available. Ignore this implicit content as localized resources take precedence over XAML.
										!isLocalized)
									{
										// At the time of writing, if useBase is true, setterPrefix will be empty.
										// This assertion serves as reminder to re-evaluate the logic if setterPrefix becomes a non-null.
										Debug.Assert(!useBase || setterPrefix.Length == 0);
										writer.AppendLineIndented((useBase ? "base." : string.Empty) + setterPrefix + contentProperty.Name + " = ");

										if (implicitContentChild.Objects.Count > 1)
										{
											throw new XamlGenerationException($"The type '{topLevelControl.Type.Name}' does not support multiple children", topLevelControl);
										}

										var xamlObjectDefinition = implicitContentChild.Objects.First();
										BuildChild(writer, implicitContentChild, xamlObjectDefinition);

										if (isInline)
										{
											writer.AppendLineIndented(",");
										}
									}
									else if (
										implicitContentChild.Value is string implicitValue
										&& !implicitValue.IsNullOrWhiteSpace()
									)
									{
										writer.AppendLineIndented(setterPrefix + contentProperty.Name + " = " + SyntaxFactory.Literal(implicitValue).ToString());

										if (isInline)
										{
											writer.AppendLineIndented(",");
										}
									}
								}
							}
						}
					}
				}
			}
		}

		private IPropertySymbol? FindContentProperty(INamedTypeSymbol elementType) => _metadataHelper.FindContentProperty(elementType);

		private INamedTypeSymbol GetAttachedPropertyType(INamedTypeSymbol type, string propertyName) => _metadataHelper.GetAttachedPropertyType(type, propertyName);

		private bool IsTypeImplemented(INamedTypeSymbol type) => _metadataHelper.IsTypeImplemented(type);

		private string GetFullGenericTypeName(INamedTypeSymbol? propertyType)
		{
			if (propertyType == null)
			{
				return string.Empty;
			}

			return "{0}.{1}".InvariantCultureFormat(propertyType.ContainingNamespace, propertyType.Name) +
				(
					propertyType.IsGenericType ?
					"<{0}>".InvariantCultureFormat(propertyType.TypeArguments.Select(ts => GetFullGenericTypeName(ts as INamedTypeSymbol)).JoinBy(",")) :
					string.Empty
				);
		}

		private bool IsNativePage(INamedTypeSymbol? symbol) => IsType(symbol, Generation.NativePageSymbol.Value);

		private bool IsWindow(INamedTypeSymbol? symbol) => IsType(symbol, Generation.WindowSymbol.Value);

		private bool IsApplication(INamedTypeSymbol symbol) => IsType(symbol, Generation.ApplicationSymbol.Value);

		private bool IsResourceDictionary(XamlType xamlType) => IsType(xamlType, Generation.ResourceDictionarySymbol.Value);

		private bool IsResourceDictionarySubclass(XamlType xamlType) => xamlType.Name != "ResourceDictionary" && IsResourceDictionary(xamlType);

		private XamlMemberDefinition? FindImplicitContentMember(XamlObjectDefinition topLevelControl, string memberName = "_UnknownContent")
		{
			return topLevelControl
				.Members
				.FirstOrDefault(m => m.Member.Name == memberName);
		}

		/// <summary>
		/// How the "Resources" property of an object is built, as decided from its Resources member.
		/// </summary>
		/// <remarks>
		/// <see cref="RegisterAndBuildResources"/> emits from this, and the source location of
		/// <see cref="OwnDictionaryDeclaration"/> is stamped from it, so the two cannot disagree on which
		/// dictionary the object ends up with.
		/// </remarks>
		private readonly record struct ResourcesMember(
			XamlObjectDefinition? ExplicitDictionary,
			XamlMemberDefinition? Root,
			XamlMemberDefinition? MergedDictionaries,
			XamlMemberDefinition? ThemeDictionaries,
			XamlMemberDefinition? Source,
			XamlObjectDefinition? Subclass)
		{
			/// <summary>
			/// True when the object keeps the dictionary it creates itself and the resources are built into it.
			/// </summary>
			public bool PopulatesOwnDictionary
				=> Subclass is null && (Root != null || MergedDictionaries != null || ThemeDictionaries != null);

			/// <summary>
			/// The &lt;ResourceDictionary&gt; declaration the object's own dictionary is built from, or null when
			/// the dictionary is not the object's own (assigned from a Source or a subclass) or when the
			/// resources are declared without a dictionary element.
			/// </summary>
			public XamlObjectDefinition? OwnDictionaryDeclaration
				=> PopulatesOwnDictionary ? ExplicitDictionary : null;
		}

		/// <summary>
		/// Reads the Resources member of an object, or null when it has none.
		/// </summary>
		private ResourcesMember? FindResourcesMember(XamlObjectDefinition objectDefinition)
		{
			var resourcesMember = objectDefinition.Members.FirstOrDefault(m => m.Member.Name == "Resources");

			if (resourcesMember is null)
			{
				return null;
			}

			// To be able to have MergedDictionaries, the first node of the Resource node
			// must be an explicit resource dictionary — so the members below are read from that first
			// node, as they always have been.
			// Note: matching the type by name, rather than resolving it, is what makes an aliased or
			// same-named foreign type behave identically here and in the emission below.
			var dictionary = resourcesMember.Objects.FirstOrDefault(o => o.Type.Name == "ResourceDictionary");
			var firstNode = dictionary is null ? null : resourcesMember.Objects.First();

			return new ResourcesMember(
				// The stamped declaration is the dictionary itself, never merely the first node: markup
				// may put another object first (`<Page.Resources><Style/><ResourceDictionary>…`), and
				// attributing the dictionary to that object's line would name an element that is not one.
				ExplicitDictionary: dictionary,
				Root: firstNode is null ? resourcesMember : FindImplicitContentMember(firstNode),
				MergedDictionaries: firstNode?.Members.FirstOrDefault(m => m.Member.Name == "MergedDictionaries"),
				ThemeDictionaries: firstNode?.Members.FirstOrDefault(m => m.Member.Name == "ThemeDictionaries"),
				Source: dictionary?.Members.FirstOrDefault(m => m.Member.Name == "Source"),
				Subclass: resourcesMember.Objects.FirstOrDefault(o => IsResourceDictionarySubclass(o.Type)));
		}

		/// <summary>
		/// Processes a Resources node, creating a ResourceDictionary if needed, and saving static resources for later registration.
		/// </summary>
		/// <param name="isInInitializer">True if inside an object initialization</param>
		private void RegisterAndBuildResources(IIndentedStringBuilder writer, XamlObjectDefinition topLevelControl, bool isInInitializer)
		{
			TryAnnotateWithGeneratorSource(writer);

			if (FindResourcesMember(topLevelControl) is { } resources)
			{
				if (resources.Subclass is { } rdSubclass)
				{
					writer.AppendLineIndented("Resources = ");

					BuildTypedResourceDictionary(writer, rdSubclass);

					writer.AppendLineIndented(isInInitializer ? "," : ";");
				}
				else if (resources.PopulatesOwnDictionary)
				{
					if (isInInitializer)
					{
						writer.AppendLineIndented("Resources = {");
					}

					BuildMergedDictionaries(writer, resources.MergedDictionaries, isInInitializer, dictIdentifier: "Resources");
					BuildThemeDictionaries(writer, resources.ThemeDictionaries, isInInitializer, dictIdentifier: "Resources");
					BuildResourceDictionary(writer, resources.Root, isInInitializer, dictIdentifier: "Resources");

					if (isInInitializer)
					{
						writer.AppendLineIndented("},");
					}
				}
				else if (resources.Source is { } source)
				{
					writer.AppendLineIndented("Resources = ");
					BuildDictionaryFromSource(writer, source, dictObject: null);
					writer.AppendLineIndented(isInInitializer ? "," : ";");
				}
			}
		}

		/// <summary>
		/// Build resources declarations inside a resource dictionary.
		/// </summary>
		/// <param name="writer">The StringBuilder</param>
		/// <param name="resourcesRoot">The xaml member within which resources are declared</param>
		/// <param name="isInInitializer">Whether we're within an object initializer</param>
		/// <param name="initializers"></param>
		/// <param name="dictIdentifier"></param>
		private void BuildResourceDictionary(IIndentedStringBuilder writer, XamlMemberDefinition? resourcesRoot, bool isInInitializer, string? dictIdentifier = null, IDictionary<XamlObjectDefinition, string>? initializers = default)
		{
			TryAnnotateWithGeneratorSource(writer);
			var closingPunctuation = isInInitializer ? "," : ";";

			foreach (var resource in (resourcesRoot?.Objects).Safe())
			{
				TryAnnotateWithGeneratorSource(writer, suffix: "PerKey");
				var key = GetDictionaryResourceKey(resource, out var name);

				if (key != null)
				{
					var wrappedKey = key;
					if (!key.StartsWith("typeof(", StringComparison.InvariantCulture))
					{
						wrappedKey = "\"{0}\"".InvariantCultureFormat(key);
					}

					if (isInInitializer)
					{
						writer.AppendIndented("[");
						using (TryTernaryForLinkerHint(writer, resource))
						{
							writer.Append(wrappedKey);
						}
						writer.Append("] = ");
					}
					else
					{
						writer.AppendIndented($"{dictIdentifier}[");
						using (TryTernaryForLinkerHint(writer, resource))
						{
							writer.Append(wrappedKey);
						}
						writer.Append("] = ");
					}
					writer.AppendLine();

					if (resource.Type.Name == "StaticResource")
					{
						BuildStaticResourceResourceKeyReference(writer, resource);
					}
					else if (!ShouldLazyInitializeResource(resource))
					{
						BuildChild(writer, null, resource);
					}
					else if (_isTopLevelDictionary
						// Note: It's possible to be in a top-level ResourceDictionary file but for initializerName to be null, eg for
						// a FrameworkElement.Resources declaration inside of a template
						//
						// Actually in this case if it's non-null it's worse still, eg if the main dictionary sets an implicit style for
						// Button, and a FrameworkElement.Resources declaration in a template *also* sets an implicit Button style, we
						// don't want to use the former as a backing for the latter
						&& !_isInChildSubclass
						&& GetResourceDictionaryInitializerName(key) is string initializerName)
					{
						using (TryTernaryForLinkerHint(writer, resource))
						{
							writer.AppendLineInvariantIndented($"new global::Uno.UI.Xaml.WeakResourceInitializer(this, {initializerName})");
						}
					}
					else if (initializers?.TryGetValue(resource, out var initializerMethod) is true)
					{
						using (TryTernaryForLinkerHint(writer, resource))
						{
							writer.AppendLineInvariantIndented($"new global::Uno.UI.Xaml.WeakResourceInitializer(this, {initializerMethod})");
						}
					}
					else
					{
						using (TryTernaryForLinkerHint(writer, resource))
						{
							using (BuildLazyResourceInitializer(writer))
							{
								BuildChild(writer, null, resource);
							}
						}
					}

					writer.AppendLineIndented(closingPunctuation);
				}

				if (name != null && !_isTopLevelDictionary)
				{
					if (_namedResources.ContainsKey(name))
					{
						throw new XamlGenerationException($"There is already a resource with name '{name}'", resource);
					}
					_namedResources.Add(name, resource);
				}
			}
		}

		private IDisposable TryTernaryForLinkerHint(IIndentedStringBuilder writer, XamlObjectDefinition resource)
			=> TryLinkerHint(
				resource,
				s => writer.AppendLineIndented($"{s} ? ("),
				() => writer.AppendLineIndented("): null")
			);

		private IDisposable TrySingleLineIfForLinkerHint(IIndentedStringBuilder writer, XamlObjectDefinition resource)
			=> TryLinkerHint(
				resource,
				s => writer.AppendLineIndented($"if({s})"),
				() => { }
			);

		private IDisposable TryLinkerHint(XamlObjectDefinition resource, Action<string> prefix, Action suffix)
		{
			var hintEnabled = false;

			if (_xamlResourcesTrimming)
			{
				var styleTargetType = (resource.Type.Name == "Style" || resource.Type.Name == "ControlTemplate")
						? resource.Members.FirstOrDefault(m => m.Member.Name == "TargetType")?.Value as string
						: null;

				if (styleTargetType != null)
				{
					var symbol = GetType(styleTargetType);

					if (IsType(symbol, Generation.DependencyObjectSymbol.Value))
					{
						var safeTypeName = LinkerHintsHelpers.GetPropertyAvailableName(symbol.GetFullMetadataName());
						var linkerHintClass = LinkerHintsHelpers.GetLinkerHintsClassName(_defaultNamespace);

						prefix($"global::{linkerHintClass}.{safeTypeName}");

						hintEnabled = true;
					}
				}
			}

			return Disposable.Create(() =>
			{
				if (hintEnabled)
				{
					suffix();
				}
			});
		}

		/// <summary>
		/// Whether this resource should be lazily initialized.
		/// </summary>
		private bool ShouldLazyInitializeResource(XamlObjectDefinition resource)
		{
			var typeName = resource.Type.Name;
			var symbol = GetType(resource.Type);

			if (resource.Members.Any(HasXNameProperty)

				// Disable eager materialization for internal resource dictionaries
				// where x:Name members are not used
				&& !_isTopLevelDictionary && !_isUnoAssembly && !_isUnoFluentAssembly)
			{
				return false;
			}

			if (!IsTypeImplemented(symbol))
			{
				// Lazily initialize not-implemented types, since there's no point creating them except to surface an error if explicitly required
				return true;
			}

			if (
				typeName == "Style"
				|| typeName == "ControlTemplate"
				|| typeName == "DataTemplate"
				|| symbol.Is(Generation.BrushSymbol.Value)
			)
			{
				// Always lazily initialize these types, since they may be large or many being unused (e.g. brushes)
				return true;
			}

			// If value declaration contains no markup, we can safely create it eagerly. Otherwise, we will wrap it in a lazy initializer
			// to be able to handle lexically-forward resource references correctly.
			return HasDescendantsWithMarkupExtension(resource);
		}

		/// <summary>
		/// Wrap ResourceDictionary resource in a lazy-initializer function.
		/// </summary>
		private IDisposable BuildLazyResourceInitializer(IIndentedStringBuilder writer)
		{
			var currentScope = CurrentResourceOwnerName;
			var resourceOwnerScope = ResourceOwnerScope();

			var bodyDisposable = writer.BlockInvariant($"new global::Uno.UI.Xaml.WeakResourceInitializer({currentScope}, {CurrentResourceOwner} => ");

			writer.AppendLineInvariantIndented($"return ");

			var indent = writer.Indent();

			return new DisposableAction(() =>
			{
				resourceOwnerScope.Dispose();
				indent.Dispose();
				writer.AppendLineInvariantIndented(";");
				bodyDisposable.Dispose();
				writer.AppendLineIndented(")");
			});
		}

		/// <summary>
		/// Populate MergedDictionaries property of a ResourceDictionary.
		/// </summary>
		private void BuildMergedDictionaries(IIndentedStringBuilder writer, XamlMemberDefinition? mergedDictionaries, bool isInInitializer, string? dictIdentifier = null, bool isSetExtensionMethod = false)
		{
			TryAnnotateWithGeneratorSource(writer);
			BuildDictionaryCollection(writer, mergedDictionaries, isInInitializer, propertyName: "MergedDictionaries", isDict: false, dictIdentifier, isSetExtensionMethod);
		}

		/// <summary>
		/// Populate ThemeDictionaries property of a ResourceDictionary.
		/// </summary>
		private void BuildThemeDictionaries(IIndentedStringBuilder writer, XamlMemberDefinition? themeDictionaries, bool isInInitializer, string? dictIdentifier = null, bool isSetExtensionMethod = false)
		{
			TryAnnotateWithGeneratorSource(writer);
			BuildDictionaryCollection(writer, themeDictionaries, isInInitializer, propertyName: "ThemeDictionaries", isDict: true, dictIdentifier, isSetExtensionMethod);
		}

		/// <summary>
		/// Build a collection of ResourceDictionaries.
		/// </summary>
		private void BuildDictionaryCollection(IIndentedStringBuilder writer, XamlMemberDefinition? dictionaries, bool isInInitializer, string propertyName, bool isDict, string? dictIdentifier, bool isSetExtensionMethod)
		{
			TryAnnotateWithGeneratorSource(writer);
			if (dictionaries == null)
			{
				return;
			}

			if (isInInitializer)
			{
				writer.AppendLineInvariantIndented("{0} = {{", propertyName);
			}
			else
			{
				writer.AppendLineInvariantIndented("// {0}", propertyName);
			}

			for (int i = 0; i < dictionaries.Objects.Count; i++)
			{
				var dictObject = dictionaries.Objects[i];
				var source = dictObject.Members.FirstOrDefault(m => m.Member.Name == "Source");
				if (source != null && dictObject.Members.Any(m => m.Member.Name == "_UnknownContent"))
				{
					throw new XamlGenerationException("Local values are not allowed in resource dictionary with Source set", dictObject);
				}

				var key = GetDictionaryResourceKey(dictObject);
				if (isDict && key == null)
				{
					throw new XamlGenerationException("Each dictionary entry must have a 'Key'", dictObject);
				}

				var former = _themeDictionaryCurrentlyBuilding; //Will 99% of the time be null.
				if (isDict)
				{
					_themeDictionaryCurrentlyBuilding = key;
				}

				if (!isSetExtensionMethod)
				{
					if (!isInInitializer && !isDict)
					{
						writer.AppendLineInvariantIndented("{0}.{1}.Add(", dictIdentifier, propertyName);
					}
					else if (!isInInitializer && isDict)
					{
						writer.AppendLineInvariantIndented("{0}.{1}[\"{2}\"] = ", dictIdentifier, propertyName, key);
					}
					else if (isInInitializer && isDict)
					{
						writer.AppendLineInvariantIndented("[\"{0}\"] = ", key);
					}
				}

				using (isDict ? BuildLazyResourceInitializer(writer) : null)
				{
					if (source != null)
					{
						BuildDictionaryFromSource(writer, source, dictObject);
					}
					else
					{
						InitializeAndBuildResourceDictionary(writer, dictObject, setIsParsing: false);
					}
				}

				if (isSetExtensionMethod)
				{
					if (i < dictionaries.Objects.Count - 1)
					{
						writer.AppendLineIndented(",");
					}
				}
				else if (isInInitializer)
				{
					writer.AppendLineIndented(",");
				}
				else if (!isDict)
				{
					writer.AppendLineIndented(");");
				}
				else
				{
					writer.AppendLineIndented(";");
				}

				_themeDictionaryCurrentlyBuilding = former;
			}

			if (isInInitializer && !isSetExtensionMethod)
			{
				writer.AppendLineIndented("},");
			}
		}

		/// <summary>
		/// Try to create a ResourceDictionary assignment from supplied Source property.
		/// </summary>
		private void BuildDictionaryFromSource(IIndentedStringBuilder writer, XamlMemberDefinition sourceDef, XamlObjectDefinition? dictObject)
		{
			TryAnnotateWithGeneratorSource(writer);
			var source = (sourceDef?.Value as string)?.Replace('\\', '/');

			var customResourceResourceId = GetCustomResourceResourceId(sourceDef);

			if (source == null && customResourceResourceId == null)
			{
				return;
			}

			var sourceProp = source != null ?
				_globalStaticResourcesMap.FindTargetPropertyForMergedDictionarySource(_fileDefinition, source) :
				null;

			if (sourceProp != null)
			{
				writer.AppendLineInvariantIndented("global::{0}.GlobalStaticResources.{1}", _defaultNamespace, sourceProp);
			}
			else
			{
				var innerSource = source != null ?
					"\"{0}\"".InvariantCultureFormat(source) :
					GetCustomResourceRetrieval(customResourceResourceId, "string");
				var currentAbsolutePath = _globalStaticResourcesMap.GetSourceLink(_fileDefinition);
				writer.AppendLineIndented("// Source not resolved statically, falling back on external resource retrieval.");
				writer.AppendLineInvariantIndented("global::Uno.UI.ResourceResolver.RetrieveDictionaryForSource({0}, \"{1}\")", innerSource, currentAbsolutePath);
			}

			if (dictObject is not null)
			{
				var mergedDictionaries = dictObject.Members.FirstOrDefault(m => m.Member.Name == "MergedDictionaries");
				if (mergedDictionaries is not null)
				{
					writer.AppendLineInvariantIndented(".AddMergedDictionaries(");
					BuildMergedDictionaries(writer, mergedDictionaries, isInInitializer: false, isSetExtensionMethod: true);
					writer.AppendLineInvariantIndented(")");
				}

				var themeDictionaries = dictObject.Members.FirstOrDefault(m => m.Member.Name == "ThemeDictionaries");
				if (themeDictionaries is not null)
				{
					GenerateError(writer, "Nested ThemeDictionaries are not yet supported.", themeDictionaries);
				}
			}
		}

		private bool IsTextBlock(INamedTypeSymbol? symbol)
		{
			return IsType(symbol, Generation.TextBlockSymbol.Value);
		}

		private void TryExtractAutomationId(XamlMemberDefinition member, string[] targetMembers, ref string? uiAutomationId)
		{
			if (!uiAutomationId.IsNullOrEmpty())
			{
				return;
			}

			var fullMemberName = $"{FindType(member.Member.DeclaringType)?.GetFullMetadataName()}.{member.Member.Name}";

			// Try to match each potential candidate by comparing based only on the name of the member first.
			// If that fails, try matching based on the full metadata name of the member
			var hasUiAutomationMapping = targetMembers
				.Any(candidateMember =>
					(!candidateMember.Contains(".") && candidateMember == member.Member.Name) ||
					candidateMember == fullMemberName
				);

			if (!hasUiAutomationMapping)
			{
				return;
			}

			var bindingMembers = member
				.Objects
				.FirstOrDefault(o => o.Type.Name == "Binding" || o.Type.Name == "TemplateBinding")
				?.Members
				.ToArray();

			string? bindingPath;

			// Checks the first binding member, which can be used to implicitlty declare the binding path (i.e. without
			// declaring a "Path=" specifier). Otherwise, the we look for any explicit binding path declaration.
			var firstBindingMember = bindingMembers?.FirstOrDefault();
			if (firstBindingMember != null &&
				(firstBindingMember.Member.Name == "Path" ||
				 firstBindingMember.Member.Name == "_PositionalParameters" ||
				 firstBindingMember.Member.Name.IsNullOrWhiteSpace())
			)
			{
				bindingPath = firstBindingMember.Value?.ToString();
			}
			else
			{
				bindingPath = bindingMembers
					?.FirstOrDefault(bindingMember => bindingMember.Member.Name == "Path")
					?.Value
					?.ToString();
			}

			if (bindingPath.IsNullOrEmpty())
			{
				return;
			}

			// Replace bracket-based notation with dot notation.
			// ex: [FirstMember][SecondMember] --> FirstMember.SecondMember
			uiAutomationId = new string(bindingPath
				.TrimStart("Parent")
				.Replace("][", ".")
				.Where(c => c != '[' && c != ']')
				.ToArray());
		}

		private void BuildExtendedProperties(IIndentedStringBuilder outerwriter, XamlObjectDefinition objectDefinition, bool useGenericApply = false)
		{
			_generatorContext.CancellationToken.ThrowIfCancellationRequested();

			TryAnnotateWithGeneratorSource(outerwriter);
			var objectUid = GetObjectUid(objectDefinition);

			var extendedProperties = GetExtendedProperties(objectDefinition);
			var hasChildrenWithPhase = HasChildrenWithPhase(objectDefinition);
			var objectDefinitionType = FindType(objectDefinition.Type);
			var isFrameworkElement = IsType(objectDefinitionType, Generation.FrameworkElementSymbol.Value);
			var hasIsParsing = HasIsParsing(objectDefinitionType);

			if (extendedProperties.Any() || hasChildrenWithPhase || isFrameworkElement || hasIsParsing || !objectUid.IsNullOrEmpty())
			{
				if (!useGenericApply && objectDefinitionType is null)
				{
					throw new XamlGenerationException($"The type '{objectDefinition.Type}' could not be found", objectDefinition);
				}

				var isInsideFrameworkTemplate = IsMemberInsideFrameworkTemplate(objectDefinition).isInside;
				// Template members get their templated parent from the materializing template's settings. This only
				// gates the OnTemplateMemberCreated call below; the signature is shaped by isInsideFrameworkTemplate.
				var needsTemplatedParent = isInsideFrameworkTemplate
					&& IsType(objectDefinitionType, Generation.DependencyObjectSymbol.Value);

				// Every apply block inside a template takes the settings, even when the object itself has no
				// templated parent to receive: a nested apply for a descendant that does need them passes
				// __settings along from here, so it has to be in scope even here.
				using (var writer = CreateApplyBlock(outerwriter, objectDefinition, passTemplateSettings: isInsideFrameworkTemplate))
				{
					XamlMemberDefinition? uidMember = null;
					XamlMemberDefinition? nameMember = null;
					ComponentDefinition? componentDefinition = null;
					string? uiAutomationId = null;
					string[]? extractionTargetMembers = null;

					if (_isUiAutomationMappingEnabled)
					{
						// Look up any potential UI automation member mappings available for the current object definition
						extractionTargetMembers = _uiAutomationMappings
							?.FirstOrDefault(m => _metadataHelper.FindTypeByFullName(m.Key) is INamedTypeSymbol mappingKeySymbol && (IsType(objectDefinitionType, mappingKeySymbol) || IsImplementingInterface(objectDefinitionType, mappingKeySymbol)))
							.Value
							?.ToArray() ?? [];
					}

					if (hasChildrenWithPhase)
					{
						writer.AppendIndented(GenerateRootPhases(objectDefinition, writer.AppliedParameterName) ?? "");
					}

					if (needsTemplatedParent)
					{
						writer.AppendLineIndented(TemplateMemberCreatedStatement);
					}

					componentDefinition = CurrentScope.Components.FirstOrDefault(x => x.XamlObject == objectDefinition);
					if (componentDefinition is { } || // element can also be register for component by a descendant DO as its resource provider
						HasXBindMarkupExtension(objectDefinition) ||
						HasMarkupExtensionNeedingComponent(objectDefinition))
					{
						writer.AppendLineIndented($"/* _isTopLevelDictionary:{_isTopLevelDictionary} */");
						if (!_isTopLevelDictionary || isInsideFrameworkTemplate)
						{
							componentDefinition ??= AddComponentForCurrentScope(objectDefinition);

							var componentName = componentDefinition.MemberName;

							writer.AppendLineIndented($"__that.{componentName} = {writer.AppliedParameterName};");

							if (isInsideFrameworkTemplate
								&& HasMarkupExtensionNeedingComponent(objectDefinition)
								&& IsDependencyObject(objectDefinition)
								&& !IsUIElement(objectDefinitionType))
							{
								// Ensure that the namescope is property propagated to instances
								// that are not UIElements in order for ElementName to resolve properly
								writer.AppendLineIndented($"global::Microsoft.UI.Xaml.NameScope.SetNameScope({writer.AppliedParameterName}, __nameScope);");
							}
						}
						else if (isFrameworkElement && HasMarkupExtensionNeedingComponent(objectDefinition))
						{
							// Register directly for binding updates on the resource referencer itself, since we're inside a top-level ResourceDictionary
							using (writer.BlockInvariant("{0}.Loading += (obj, args) =>", writer.AppliedParameterName))
							{
								writer.AppendLineIndented("((DependencyObject)obj).UpdateResourceBindings();");
							}
							writer.AppendLineIndented(";");
						}
					}

					var lazyProperties = extendedProperties.Where(IsLazyVisualStateManagerProperty).ToArray();

					foreach (var member in extendedProperties.Except(lazyProperties))
					{
						_generatorContext.CancellationToken.ThrowIfCancellationRequested();

						if (extractionTargetMembers != null)
						{
							TryExtractAutomationId(member, extractionTargetMembers, ref uiAutomationId);
						}

						if (HasMarkupExtension(member))
						{
							if (!IsXLoadMember(member))
							{
								TryAnnotateWithGeneratorSource(writer);
								BuildComplexPropertyValue(writer, member, writer.AppliedParameterName + ".", writer.AppliedParameterName, componentDefinition: componentDefinition);
							}
							else
							{
								writer.AppendLineIndented($"/* Skipping x:Load attribute already applied to ElementStub */");
							}
						}
						else if (HasCustomMarkupExtension(member))
						{
							if (IsAttachedProperty(member) && FindPropertyType(member.Member) != null)
							{
								BuildSetAttachedProperty(writer, writer.AppliedParameterName, member, objectUid ?? "", isCustomMarkupExtension: true);
							}
							else
							{
								BuildCustomMarkupExtensionPropertyValue(writer, member, writer.AppliedParameterName, _isTopLevelDictionary ? null : $"(({CurrentScope.ClassName})__that)");
							}
						}
						else if (member.Objects.Count > 0)
						{
							if (member.Member.Name == "_UnknownContent") // So : FindType(member.Owner.Type) is INamedTypeSymbol type && IsCollectionOrListType(type)
							{
								foreach (var item in member.Objects)
								{
									writer.AppendLineIndented($"{writer.AppliedParameterName}.Add(");
									using (writer.Indent())
									{
										if (objectDefinitionType?.AllInterfaces.Any(i => i.OriginalDefinition.Equals(Generation.IDictionaryOfTKeySymbol.Value, SymbolEqualityComparer.Default)) == true &&
											GetDictionaryResourceKey(item) is string dictionaryKey)
										{
											writer.AppendLineIndented($"\"{dictionaryKey}\",");
										}
										BuildChild(writer, member, item);
									}
									writer.AppendLineIndented(");");
								}
							}
							else if (!IsType(objectDefinition.Type, member.Member.DeclaringType))
							{
								var ownerType = GetType(member.Member.DeclaringType!);

								var propertyType = GetPropertyTypeByOwnerSymbol(ownerType, member.Member.Name, member.LineNumber, member.LinePosition);

								if (member.Objects.Count == 1 && member.Objects[0] is var child && IsAssignableTo(child.Type, propertyType))
								{
									writer.AppendLineInvariantIndented(
										"{0}.Set{1}({2}, ",
										ownerType.GetFullyQualifiedTypeIncludingGlobal(),
										member.Member.Name,
										writer.AppliedParameterName
									);

									using (writer.Indent())
									{
										BuildChild(writer, member, member.Objects[0]);
									}

									writer.AppendLineIndented(");");
								}
								else if (IsExactlyCollectionOrListType(propertyType))
								{
									// If the property is specifically an IList or an ICollection
									// we can use C#'s collection initializer.
									writer.AppendLineInvariantIndented(
										"{0}.Set{1}({2}, ",
										ownerType.GetFullyQualifiedTypeIncludingGlobal(),
										member.Member.Name,
										writer.AppliedParameterName
									);

									using (writer.BlockInvariant("new[]"))
									{
										foreach (var inner in member.Objects)
										{
											BuildChild(writer, member, inner);
											writer.AppendIndented(",");
										}
									}

									writer.AppendLineIndented(");");
								}
								else if (IsCollectionOrListType(propertyType))
								{
									// If the property is a concrete type that implements an IList or
									// an ICollection, we must get the property and call add explicitly
									// on it.
									var localCollectionName = $"{writer.AppliedParameterName}_collection_{_collectionIndex++}";

									var getterMethod = $"Get{member.Member.Name}";

									if (ownerType.GetFirstMethodWithName(getterMethod) is not null)
									{
										// Attached property
										writer.AppendLineIndented(
											$"var {localCollectionName} = {ownerType.GetFullyQualifiedTypeIncludingGlobal()}.{getterMethod}({writer.AppliedParameterName});"
										);
									}
									else
									{
										// Plain object
										writer.AppendLineIndented(
											$"var {localCollectionName} = {writer.AppliedParameterName}.{member.Member.Name};"
										);
									}

									foreach (var inner in member.Objects)
									{
										writer.AppendIndented($"{localCollectionName}.Add(");

										BuildChild(writer, member, inner);

										writer.AppendLineIndented(");");
									}
								}
								else if (member.Objects.Count == 1)
								{
									var childType = GetType(member.Objects[0].Type).GetFullyQualifiedTypeExcludingGlobal();
									throw new XamlGenerationException($"Cannot assign child of type '{childType}' to property of type '{propertyType.GetFullyQualifiedTypeExcludingGlobal()}'", member.Objects[0]);
								}
								else
								{
									throw new XamlGenerationException($"The property '{member.Member.Name}' of type '{propertyType}' does not support adding multiple objects", member);
								}
							}
							else
							{
								// GenerateWarning(writer, $"Unknown type {objectDefinition.Type} for property {member.Member.DeclaringType}");
							}
						}
						else
						{
							var isMemberInsideResourceDictionary = IsMemberInsideResourceDictionary(objectDefinition);
							var value = member.Value?.ToString();
							var registersSubject = false;

							if (
								IsXNameMember(member, objectDefinition.Type)
								&& !isMemberInsideResourceDictionary.isInside
							)
							{
								ValidateName(value, member);

								// One call registers the name and fills the subject, when both are needed and the helper exists.
								registersSubject = !HasNamedElementProperties
									&& UseMarkupHelpers
									&& member.Member.Name == "Name"
									&& !IsAttachedProperty(member);

								if (registersSubject)
								{
									writer.AppendLineIndented($@"{GlobalPrefix}Uno.UI.Helpers.MarkupHelper.RegisterName(__nameScope, __that._{SanitizeResourceName(value)}Subject, ""{value}"", {writer.AppliedParameterName});");
								}
								else
								{
									writer.AppendLineIndented($@"__nameScope.RegisterName(""{value}"", {writer.AppliedParameterName});");
								}
							}

							if (
								member.Member.Name == "Name"
								&& !IsAttachedProperty(member)
								&& !isMemberInsideResourceDictionary.isInside
							)
							{
								nameMember = member;

								var type = FindType(objectDefinition.Type)?.GetFullyQualifiedTypeIncludingGlobal();

								if (type == null)
								{
									throw new XamlGenerationException($"Unable to find type '{objectDefinition.Type}'", objectDefinition);
								}

								if (HasNamedElementProperties)
								{
									writer.AppendLineInvariantIndented("__that.{0} = {1};", value, writer.AppliedParameterName);
								}
								else if (!registersSubject)
								{
									writer.AppendLineInvariantIndented("__that._{0}Subject.ElementInstance = {1};", SanitizeResourceName(value), writer.AppliedParameterName);
								}

								if (IsXNameMember(member, objectDefinition.Type) && IsXNameProvider(objectDefinition.Type))
								{
									BuildSetXName(writer, value);
								}

								// value is validated as non-null in ValidateName call above.
								RegisterBackingField(type, value!, FindObjectFieldAccessibility(objectDefinition));
							}
							else if (IsXNameMember(member, objectDefinition.Type))
							{
								writer.AppendLineInvariantIndented("// x:Name {0}", member.Value, member.Value);

								if (IsXNameProvider(objectDefinition.Type))
								{
									BuildSetXName(writer, value);
								}
							}
							else if (member.Member.Name == "Key")
							{
								writer.AppendLineInvariantIndented("// Key {0}", member.Value, member.Value);
							}
							else if (member.Member.Name == "DeferLoadStrategy"
								&& member.Member.PreferredXamlNamespace == XamlConstants.XamlXmlNamespace)
							{
								writer.AppendLineInvariantIndented("// DeferLoadStrategy {0}", member.Value);
							}
							else if (IsXLoadMember(member))
							{
								writer.AppendLineInvariantIndented("// Load {0}", member.Value);
							}
							else if (member.Member.Name == "Uid")
							{
								uidMember = member;
								writer.AppendLineIndented($"{GlobalPrefix}Uno.UI.Helpers.MarkupHelper.SetXUid({writer.AppliedParameterName}, \"{objectUid}\");");
							}
							else if (member.Member.Name == "FieldModifier")
							{
								writer.AppendLineInvariantIndented("// FieldModifier {0}", member.Value);
							}
							else if (member.Member.Name == "Phase")
							{
								writer.AppendLineIndented($"{GlobalPrefix}Uno.UI.FrameworkElementHelper.SetRenderPhase({writer.AppliedParameterName}, {member.Value});");
							}
							else if (member.Member.Name == "DefaultBindMode"
								&& member.Member.PreferredXamlNamespace == XamlConstants.XamlXmlNamespace)
							{
								writer.AppendLineInvariantIndented("// DefaultBindMode {0}", member.Value);
							}
							else if (member.Member.Name == "Class" && member.Member.PreferredXamlNamespace == XamlConstants.XamlXmlNamespace)
							{
								writer.AppendLineInvariantIndented("// Class {0}", member.Value, member.Value);
							}
							else if (
								member.Member.Name == "TargetName" &&
								IsAttachedProperty(member) &&
								member.Member.DeclaringType?.Name == "Storyboard"
							)
							{
								if (member.Value == null)
								{
									throw new XamlGenerationException("The TargetName property cannot be empty", member);
								}

								var memberGlobalizedType = FindType(member.Member.DeclaringType)?.GetFullyQualifiedTypeIncludingGlobal() ?? GetGlobalizedTypeName(member.Member.DeclaringType.Name);
								if (UseMarkupHelpers)
								{
									writer.AppendLineInvariantIndented(@"{0}Uno.UI.Helpers.MarkupHelper.SetStoryboardTarget({3}, ""{1}"", _{2}Subject);",
										GlobalPrefix,
										this.RewriteAttachedPropertyPath(member.Value.ToString() ?? ""),
										member.Value,
										writer.AppliedParameterName);
								}
								else
								{
									writer.AppendLineInvariantIndented(@"{0}.SetTargetName({2}, ""{1}"");",
										memberGlobalizedType,
										this.RewriteAttachedPropertyPath(member.Value.ToString() ?? ""),
										writer.AppliedParameterName);

									writer.AppendLineInvariantIndented("{0}.SetTarget({2}, _{1}Subject);",
										memberGlobalizedType,
										member.Value,
										writer.AppliedParameterName);
								}

								// WinUI resolves TargetName when the storyboard begins (VSM tolerates a miss), so a name missing
								// from this scope gets a runtime-bound subject instead of failing the build.
								CurrentScope.ReferencedElementNames.Add(member.Value.ToString() ?? "");
							}
							else if (
								member.Member.Name == "TargetName" &&
								!IsAttachedProperty(member) &&
								(member.Member.DeclaringType?.Name.EndsWith("ThemeAnimation", StringComparison.Ordinal) ?? false)
							)
							{
								// Those special animations (xxxThemeAnimation) needs to resolve their target at runtime.
								writer.AppendLineInvariantIndented(@"NameScope.SetNameScope({0}, __nameScope);", writer.AppliedParameterName);
							}
							else if (
								member.Member.Name == "TargetProperty" &&
								IsAttachedProperty(member) &&
								member.Member.DeclaringType?.Name == "Storyboard"
							)
							{
								if (member.Value == null)
								{
									throw new XamlGenerationException("The TargetProperty property cannot be empty", member);
								}

								var memberGlobalizedType = FindType(member.Member.DeclaringType)?.GetFullyQualifiedTypeIncludingGlobal() ?? GetGlobalizedTypeName(member.Member.DeclaringType.Name);
								writer.AppendLineInvariantIndented(@"{0}.SetTargetProperty({2}, ""{1}"");",
									memberGlobalizedType,
									this.RewriteAttachedPropertyPath(member.Value.ToString() ?? ""),
									writer.AppliedParameterName);
							}
							else if (
								member.Member.DeclaringType?.Name == "RelativePanel" &&
								IsAttachedProperty(member) &&
								IsRelativePanelSiblingProperty(member.Member.Name)
							)
							{
								var memberGlobalizedType = FindType(member.Member.DeclaringType)?.GetFullyQualifiedTypeIncludingGlobal() ?? GetGlobalizedTypeName(member.Member.DeclaringType.Name);
								writer.AppendLineInvariantIndented(@"{0}.Set{1}({2}, _{3}Subject);",
									memberGlobalizedType,
									member.Member.Name,
									writer.AppliedParameterName,
									member.Value);
							}
							else
							{
								IEventSymbol? eventSymbol = null;
								var declaringTypeSymbol = FindType(member.Member.DeclaringType);
								if (
									!IsType(declaringTypeSymbol, objectDefinitionType)
									|| IsAttachedProperty(member)
									|| (eventSymbol = _metadataHelper.FindEventType(declaringTypeSymbol, member.Member.Name)) != null
								)
								{
									if (_metadataHelper.FindPropertyTypeByOwnerSymbol(declaringTypeSymbol, member.Member.Name) != null)
									{
										BuildSetAttachedProperty(writer, writer.AppliedParameterName, member, objectUid ?? "", isCustomMarkupExtension: false);
									}
									else if (eventSymbol != null)
									{
										GenerateInlineEvent(writer.AppliedParameterName, writer, member, eventSymbol, componentDefinition);
									}
									else
									{
										GenerateError(
											writer,
											$"Property '{member.Member.PreferredXamlNamespace}:{member.Member}' is not available on '{member.Member.DeclaringType?.Name}', value is '{member.Value}'",
											member
										);
									}
								}
							}
						}
					}

					var implicitContentChild = FindImplicitContentMember(objectDefinition);
					var lazyContentProperty = FindLazyContentProperty(implicitContentChild, objectDefinitionType);

					if (lazyProperties.Length > 0 || lazyContentProperty != null)
					{
						// This block is used to generate lazy initializations of some
						// inner VisualStateManager properties in VisualState and VisualTransition.
						// This allows for faster materialization of controls, avoiding the construction
						// of inferequently used objects graphs.

						void BuildLazyBody(IIndentedStringBuilder lazyWriter)
						{
							BuildLiteralLazyVisualStateManagerProperties(lazyWriter, objectDefinition, writer.AppliedParameterName);

							if (implicitContentChild != null && lazyContentProperty != null)
							{
								lazyWriter.AppendLineIndented($"{writer.AppliedParameterName}.{lazyContentProperty.Name} = ");

								var xamlObjectDefinition = implicitContentChild.Objects.First();
								BuildChild(lazyWriter, implicitContentChild, xamlObjectDefinition);
								lazyWriter.AppendLineIndented($";");
							}
						}

						if (UseMarkupHelpers && writer.IsTemplateDispatched)
						{
							// The lazy content is one more case of the dispatch method, rather than a lambda closing on the state.
							var lazyIndex = CurrentScope.ApplyCases.Count;
							CurrentScope.ApplyCases.Add(null);

							var lazyWriter = new IndentedStringBuilder();
							BuildLazyBody(lazyWriter);
							CurrentScope.ApplyCases[lazyIndex] = new ApplyCase(writer.AppliedType, lazyWriter.ToString(), writer.LocalResourceOwner, IsLazy: true);

							writer.AppendLineIndented(
								$"global::Uno.UI.Helpers.MarkupHelper.Set{objectDefinition.Type.Name}Lazy({writer.AppliedParameterName}, __that.{XamlLazyApplyBlockIIndentedStringBuilder.DispatcherMember}, {~lazyIndex}, __nameScope, __settings, {writer.LocalResourceOwner ?? "null"});");
						}
						else
						{
							using (writer.BlockInvariant($"global::Uno.UI.Helpers.MarkupHelper.Set{objectDefinition.Type.Name}Lazy({writer.AppliedParameterName}, () => "))
							{
								BuildLazyBody(writer);
							}
							writer.AppendLineIndented($");");
						}
					}

					if (IsFrameworkElement(objectDefinition.Type))
					{
						if (_isHotReloadEnabled)
						{
							writer.AppendLineIndented(
								$"global::Uno.UI.FrameworkElementHelper.SetBaseUri(" +
								$"{writer.AppliedParameterName}, " +
								$"__baseUri_{_fileUniqueId}, " +
								$"{FileUriLiteral}, " +
								$"{objectDefinition.LineNumber}, " +
								$"{objectDefinition.LinePosition}" +
								$");");
						}
						else
						{
							writer.AppendLineIndented($"global::Uno.UI.FrameworkElementHelper.SetBaseUri({writer.AppliedParameterName}, __baseUri_{_fileUniqueId});");
						}
					}

					if (IsNotFrameworkElementButNeedsSourceLocation(objectDefinition) && _isHotReloadEnabled)
					{
						TrySetOriginalSourceLocation(writer, $"{writer.AppliedParameterName}", objectDefinition);
					}

					// The dictionary of the Resources property is created by the owner itself, so its location
					// is stamped here rather than where dictionary instances are built. Only a FrameworkElement
					// has that property; the Application is stamped in BuildApplicationInitializerBody.
					if (_isHotReloadEnabled
						&& isFrameworkElement
						&& FindResourcesMember(objectDefinition)?.OwnDictionaryDeclaration is { } resourcesDeclaration)
					{
						TrySetOriginalSourceLocation(writer, $"{writer.AppliedParameterName}.Resources", resourcesDeclaration);
					}

					if (_isUiAutomationMappingEnabled)
					{
						// Prefer using the Uid or the Name if their value has been explicitly assigned
						var assignedUid = uidMember?.Value?.ToString();
						var assignedName = nameMember?.Value?.ToString();

						if (!assignedUid.IsNullOrEmpty())
						{
							uiAutomationId = assignedUid;
						}
						else if (!assignedName.IsNullOrEmpty())
						{
							uiAutomationId = assignedName;
						}

						BuildUiAutomationId(writer, writer.AppliedParameterName, uiAutomationId, objectDefinition);
					}

					BuildStatementLocalizedProperties(writer, objectDefinition, writer.AppliedParameterName);

					if (hasIsParsing)
					{
						// This should always be the last thing called when an element is parsed.
						writer.AppendLineInvariantIndented("{0}.CreationComplete();", writer.AppliedParameterName);
					}
				}
			}

			// Local function used to build a property/value for any custom MarkupExtensions
			void BuildCustomMarkupExtensionPropertyValue(IIndentedStringBuilder writer, XamlMemberDefinition member, string closure, string? resourceOwner)
			{
				var propertyValue = GetCustomMarkupExtensionValue(member, closure, resourceOwner);
				if (!propertyValue.IsNullOrEmpty())
				{
					// AppendLineIndented rather than a hardcoded CRLF: every other line of the generated
					// file ends with Environment.NewLine, so a literal "\r\n" here is the one place a
					// Unix build produces a file with mixed line endings.
					writer.AppendLineIndented($"{closure}.{member.Member.Name} = {propertyValue};");
				}
			}
		}

		private static bool IsNotFrameworkElementButNeedsSourceLocation(XamlObjectDefinition objectDefinition)
			=> objectDefinition.Type.Name is "VisualState" or "AdaptiveTrigger" or "StateTrigger";

		private void ValidateName(string? value, IXamlLocation location)
		{
			// Nullable suppressions are due to https://github.com/dotnet/roslyn/issues/55507
			if (!SyntaxFacts.IsValidIdentifier(value!))
			{
				throw new XamlGenerationException($"The value '{value}' is an invalid value for 'Name' property", location);
			}

			if (!CurrentScope.DeclaredNames.Add(value!))
			{
				throw new XamlGenerationException($"The name '{value}' is already defined in this scope", location);
			}
		}

		private IPropertySymbol? FindLazyContentProperty(XamlMemberDefinition? implicitContentChild, INamedTypeSymbol? elementType)
		{
			if (implicitContentChild != null && elementType != null)
			{
				var contentProperty = FindContentProperty(elementType);

				if (contentProperty != null && IsLazyVisualStateManagerProperty(contentProperty) && !HasDescendantsWithXName(implicitContentChild))
				{
					return contentProperty;
				}
			}

			return null;
		}

		private bool IsXLoadMember(XamlMemberDefinition member) =>
			member.Member.Name == "Load"
			&& member.Member.PreferredXamlNamespace == XamlConstants.XamlXmlNamespace;

		private void GenerateInlineEvent(string? closureName, IIndentedStringBuilder writer, XamlMemberDefinition member, IEventSymbol eventSymbol, ComponentDefinition? componentDefinition = null)
		{
			if (eventSymbol.Type is not INamedTypeSymbol delegateSymbol)
			{
				GenerateError(writer, $"'{eventSymbol.Type}' is not a supported event", member);
				return;
			}

			// If a binding is inside a DataTemplate, the binding root in the case of an x:Bind is
			// the DataContext, not the control's instance.
			var template = IsMemberInsideFrameworkTemplate(member.Owner);
			var targetInstance = (template.isInside, _xClassName) switch
			{
				(false, _) => "this",
				(_, not null) => CurrentResourceOwnerName,
				_ => null
			};
			if (targetInstance is null)
			{
				GenerateError(writer, $"Unable to use event '{member.Member.Name}' without a backing class (use x:Class)", member);
				return;
			}
			EnsureXClassName();

			var parametersWithType = delegateSymbol
				.DelegateInvokeMethod
				?.Parameters
				.Select(p => $"{p.Type.GetFullyQualifiedTypeIncludingGlobal()} {p.Name}")
				.ToArray();
			var parameters = delegateSymbol
				.DelegateInvokeMethod
				?.Parameters
				.Select(p => p.Name)
				.ToArray();

			if (member.Objects.FirstOrDefault() is XamlObjectDefinition bind && bind.Type.Name == "Bind")
			{
				if (componentDefinition is null)
				{
					// 500 - Internal XAML Code gen error
					throw new XamlGenerationException("The component definition cannot be null", bind);
				}

				CurrentScope.XBindExpressions.Add(bind);

				var path = XBindExpressionParser.RestoreSinglePath(bind.Members.First().Value?.ToString());
				if (path is null)
				{
					throw new XamlGenerationException("x:Bind event path cannot be empty", bind);
				}

				INamedTypeSymbol GetTargetType()
				{
					if (template.isInside)
					{
						var dataTypeObject = FindMember(template.xamlObject!, "DataType", XamlConstants.XamlXmlNamespace);
						if (dataTypeObject?.Value == null)
						{
							// Check if this is a static method binding (path starts with a namespace prefix like "local:Type")
							// Static bindings don't require x:DataType because they don't access the DataContext
							var pathParts = path.Split('.');
							var isStaticBinding = pathParts.FirstOrDefault()?.Contains(":") ?? false;

							if (isStaticBinding)
							{
								// Extract the type from the static path (e.g., "local:StaticHandler" from "local:StaticHandler.OnClick")
								return GetType(RewriteNamespaces(pathParts[0]));
							}

							throw new XamlGenerationException("Unable to find x:DataType in enclosing DataTemplate for x:Bind event", bind);
						}

						return GetType(dataTypeObject.Value.ToString() ?? "");
					}
					else if (_xClassName?.Symbol is not null)
					{
						return _xClassName.Symbol;
					}
					else if (Generation.AutoGeneratedCodeBehindFiles.TryGetValue(_fileDefinition.UniqueID, out var autoGenBaseType))
					{
						// Use the XAML-derived base type when code-behind is auto-generated
						return autoGenBaseType;
					}
					else
					{
						throw new XamlGenerationException($"Unable to find the type '{_xClassName?.Namespace}.{_xClassName?.ClassName}'", bind);
					}
				}

				var targetType = GetTargetType(); // The type of the target object onto which the x:Bind path should be resolved
				var targetInstanceWeakRef = template.isInside
					// Use of __rootInstance is required to get the top-level DataContext, as it may be changed in the current visual tree by the user.
					? "(__rootInstance as global::Uno.UI.DataBinding.IWeakReferenceProvider).WeakReference"
					: $"({targetInstance} as global::Uno.UI.DataBinding.IWeakReferenceProvider).WeakReference";

				var method = ResolveXBindMethod(targetType, path, bind, canReferenceNamedElements: !template.isInside);
				var invokeTarget = (method.isStatic, template.isInside) switch
				{
					(true, _) => method.declaringType.GetFullyQualifiedTypeIncludingGlobal(), // If the method is static, the target onto which the method should be invoked is the declaringType itself
					(_, true) => $"((target.Target as {XamlConstants.Types.FrameworkElement})?.DataContext as {targetType.GetFullyQualifiedTypeIncludingGlobal()})?",
					_ => $"(target.Target as {targetType.GetFullyQualifiedTypeIncludingGlobal()})?"
				};

				var handler = RegisterChildSubclass(
					$"{member.Key}_{member.Member.Name}_Handler",
					(name, subWriter) => subWriter.AppendMultiLineIndented($$"""
							public class {{name}}(global::Uno.UI.DataBinding.ManagedWeakReference target)
							{
								public void Invoke({{parametersWithType.JoinBy(", ")}})
								{
									{{invokeTarget}}.{{method.path}}({{(method.symbol.Parameters.Any() ? parameters.JoinBy(", ") : "")}});
								}
							}
						"""));

				RegisterXBindEventInitializer(
					$"{member.Key}_{member.Member.Name}_Initialize",
					(name, subWriter) => subWriter.AppendMultiLineIndented($$"""
							[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
							{{Field("bool", $"__is{name}d")}}

							[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
							private void {{name}}(bool init)
							{
								if (__is{{name}}d || {{componentDefinition.MemberName}} is null)
								{
									if (!init)
									{
										__is{{name}}d = false;
										// Note: {{componentDefinition.MemberName}} will be collected, no needs to unsubscribe
									}
									
									return;
								}

								{{componentDefinition.MemberName}}.{{member.Member.Name}} += new {{handler}}({{targetInstanceWeakRef}}).Invoke;
								__is{{name}}d = true;
							}
						"""));
			}
			else
			{
				//
				// Generate a sub-class that uses a weak ref, so the owner is not being held onto by the delegate.
				// We can use the WeakReferenceProvider to get a self reference to avoid adding the cost of the
				// creation of a WeakReference.
				// The sub-class prevents fuzzy matching of delegates by HR.
				//
				var subClass = RegisterChildSubclass(
					$"{member.Key}_{member.Member.Name}_Handler",
					(name, subWriter) => subWriter.AppendMultiLineIndented($$"""
							public class {{name}}(global::Uno.UI.DataBinding.ManagedWeakReference target)
							{
								public void Invoke({{parametersWithType.JoinBy(", ")}})
								{
									(target.Target as {{_xClassName}})?.{{member.Value}}({{parameters.JoinBy(", ")}});
								}
							}
						"""));
				writer.AppendLineIndented($"var {member.Member.Name}_Handler = new {subClass}(({targetInstance} as global::Uno.UI.DataBinding.IWeakReferenceProvider).WeakReference);");
				writer.AppendLineIndented($"/* second level */ {closureName}.{member.Member.Name} += {member.Member.Name}_Handler.Invoke;");
			}
		}

		private (string path, ITypeSymbol declaringType, IMethodSymbol symbol, bool isStatic) ResolveXBindMethod(INamedTypeSymbol contextType, string path, IXamlLocation location, bool canReferenceNamedElements)
		{
			if (path.Contains("."))
			{
				var rewrittenPath = new StringBuilder();
				ITypeSymbol currentType = contextType;

				var parts = path.Split('.').ToList();
				var isStatic = parts.FirstOrDefault()?.Contains(":") ?? false;
				if (isStatic)
				{
					// First part is a type for static method binding and should override the original source type
					currentType = contextType = GetType(RewriteNamespaces(parts[0]));
					parts.RemoveAt(0);
				}

				for (var i = 0; i < parts.Count - 1; i++)
				{
					var memberName = RewriteNamespaces(parts[i]);
					var next = currentType.GetAllMembersWithName(memberName).FirstOrDefault();

					// x:Name fields are generated alongside this code, so they are not yet members of the context type.
					var namedElement = next is null && i == 0 && !isStatic && canReferenceNamedElements
						? FindSubElementByName(_fileDefinition.Objects.First(), memberName)
						: null;

					currentType = next switch
					{
						IFieldSymbol fs => fs.Type,
						IPropertySymbol ps => ps.Type,
						null when namedElement is not null => GetType(namedElement.Type),
						null => throw new XamlGenerationException($"Unable to find member {parts[i]} on type {currentType}", location),
						_ => throw new XamlGenerationException($"The field {next.Name} is not supported for x:Bind event binding", location)
					};

					rewrittenPath.Append(memberName);
					rewrittenPath.Append("?.");
				}

				var method = currentType.GetFirstMethodWithName(parts.Last(), includeBaseTypes: true)
					?? throw new XamlGenerationException($"Failed to find {parts.Last()} on {currentType}", location);

				rewrittenPath.Append(method.Name);

				return (rewrittenPath.ToString(), contextType, method, isStatic);
			}
			else
			{
				var method = contextType.GetFirstMethodWithName(path, includeBaseTypes: true)
					?? throw new XamlGenerationException($"Failed to find {path} on {contextType}", location);

				return (method.Name, contextType, method, false);
			}
		}

		/// <summary>
		/// Build localized properties which have not been set in the xaml.
		/// </summary>
		private bool BuildInlineLocalizedProperties(IIndentedStringBuilder writer, XamlObjectDefinition objectDefinition, INamedTypeSymbol? objectDefinitionType, bool isInInitializer = true)
		{
			TryAnnotateWithGeneratorSource(writer);
			var objectUid = GetObjectUid(objectDefinition);

			var ret = false;
			if (objectUid != null)
			{
				var candidateProperties = FindLocalizableProperties(objectDefinitionType)
					.Except(objectDefinition.Members.Select(m => m.Member.Name));
				foreach (var prop in candidateProperties)
				{
					var localizedValue = BuildLocalizedResourceValue(null, prop, objectUid);
					if (localizedValue != null)
					{
						ret = true;
						if (isInInitializer)
						{
							writer.AppendLineInvariantIndented("{0} = {1},", prop, localizedValue);
						}
						else
						{
							writer.AppendLineInvariantIndented("{0} = {1};", prop, localizedValue);
						}
					}
				}
			}

			return ret;
		}

		/// <summary>
		/// Build localized properties which have not been set in the xaml.
		/// </summary>
		private void BuildStatementLocalizedProperties(IIndentedStringBuilder writer, XamlObjectDefinition objectDefinition, string closureName)
		{
			TryAnnotateWithGeneratorSource(writer);
			var objectUid = GetObjectUid(objectDefinition);

			if (objectUid != null)
			{
				var candidateAttachedProperties = FindLocalizableAttachedProperties(objectUid);
				foreach (var candidate in candidateAttachedProperties)
				{
					var localizedValue = BuildLocalizedResourceValue(candidate.ownerType, candidate.property, objectUid);
					if (localizedValue != null)
					{
						var propertyType = GetAttachedPropertyType(candidate.ownerType, candidate.property).GetFullyQualifiedTypeIncludingGlobal();
						var convertedLocalizedProperty =
							$"({propertyType})global::Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof({propertyType}),{localizedValue})";

						writer.AppendLineInvariantIndented($"{candidate.ownerType.GetFullyQualifiedTypeIncludingGlobal()}.Set{candidate.property}({closureName}, {convertedLocalizedProperty});");
					}
				}
			}
		}

		private void BuildUiAutomationId(IIndentedStringBuilder writer, string closureName, string? uiAutomationId, XamlObjectDefinition parent)
		{
			TryAnnotateWithGeneratorSource(writer);
			if (uiAutomationId.IsNullOrEmpty())
			{
				return;
			}

			writer.AppendLineInvariantIndented("// UI automation id: {0}", uiAutomationId);

			// Hosted native views are outside Uno's automation tree; UI test drivers find them by these native ids
			if (IsType(parent.Type, Generation.AndroidViewSymbol.Value))
			{
				writer.AppendLineInvariantIndented("{0}.ContentDescription = \"{1}\";", closureName, uiAutomationId);
			}
			else if (IsType(parent.Type, Generation.IOSViewSymbol.Value))
			{
				writer.AppendLineInvariantIndented("{0}.AccessibilityIdentifier = \"{1}\";", closureName, uiAutomationId);
			}
		}

		private bool IsRelativePanelSiblingProperty(string name)
		{
			return name.Equals("Above") ||
				name.Equals("Below") ||
				name.Equals("LeftOf") ||
				name.Equals("RightOf") ||
				name.Equals("AlignBottomWith") ||
				name.Equals("AlignHorizontalCenterWith") ||
				name.Equals("AlignLeftWith") ||
				name.Equals("AlignRightWith") ||
				name.Equals("AlignTopWith") ||
				name.Equals("AlignVerticalCenterWith");
		}

		private void BuildSetAttachedProperty(IIndentedStringBuilder writer, string closureName, XamlMemberDefinition member, string objectUid, bool isCustomMarkupExtension, INamedTypeSymbol? propertyType = null)
		{
			TryAnnotateWithGeneratorSource(writer);
			var literalValue = isCustomMarkupExtension
				? GetCustomMarkupExtensionValue(member, closureName)
				: BuildLiteralValue(member, propertyType: propertyType, owner: member, objectUid: objectUid);

			var memberGlobalizedType = FindType(member.Member.DeclaringType)?.GetFullyQualifiedTypeIncludingGlobal() ?? GetGlobalizedTypeName(member.Member.DeclaringType.Name);
			writer.AppendLineInvariantIndented(
				"{0}.Set{1}({3}, {2});",
				memberGlobalizedType,
				member.Member.Name,
				literalValue,
				closureName
			);
		}

		private XamlLazyApplyBlockIIndentedStringBuilder CreateApplyBlock(IIndentedStringBuilder writer, XamlObjectDefinition appliedObject, bool passTemplateSettings = false)
			=> CreateApplyBlock(writer, appliedObject, FindType(appliedObject.Type), passTemplateSettings);

		private XamlLazyApplyBlockIIndentedStringBuilder CreateApplyBlock(IIndentedStringBuilder writer, XamlObjectDefinition declaringObject, INamedTypeSymbol? appliedType, bool passTemplateSettings = false)
		{
			TryAnnotateWithGeneratorSource(writer);

			//
			// Since we're using strings to generate the code, we can't know ahead of time if
			// content will be generated only by looking at the Xaml object model.
			// For now, we only observe if the inner code has generated code, and we create
			// the apply block at that time.
			//
			string? delegateType = null;

			if (appliedType != null)
			{
				var globalizedFullyQualifiedAppliedType = GetGlobalizedTypeName(appliedType.ToString());
				if (!_xamlAppliedTypes.TryGetValue(globalizedFullyQualifiedAppliedType, out var appliedTypeIndex))
				{
					appliedTypeIndex = _xamlAppliedTypes.Count;
					_xamlAppliedTypes.Add(globalizedFullyQualifiedAppliedType, _xamlAppliedTypes.Count);
				}

				if (_isHotReloadEnabled)
				{
					// In C# HotReload mode, and with recent versions of the C# compiler,
					// nested resolution of the delegate type is less costly than it
					// used to.
					// delegateType = $"global::System.Action<global::{appliedType.ToDisplayString()}>";
				}
				else
				{
					delegateType = $"{_fileUniqueId}XamlApplyExtensions.XamlApplyHandler{appliedTypeIndex}";
				}
			}

			// Outside of Hot Reload, the blocks of a class are the cases of one dispatch method: a lambda per element
			// costs a method, a delegate and a closure each. The file-level scope of a dictionary has no instance to dispatch on.
			var isDispatched = appliedType != null
				&& !_isHotReloadEnabled
				&& (CurrentScope.IsSubclass || !_isTopLevelDictionary);

			return new XamlLazyApplyBlockIIndentedStringBuilder(
				writer,
				CurrentScope,
				declaringObject,
				appliedType,
				xamlApplyPrefix: appliedType != null && !_isHotReloadEnabled ? _fileUniqueId : null,
				delegateType,
				!_isTopLevelDictionary,
				passTemplateSettings,
				LocalResourceOwner,
				dispatchedSettings: isDispatched ? (CurrentScope.IsSubclass ? "__settings" : "null") : null);
		}

		private void RegisterPartial(string format, params object[] values)
		{
			_partials.Add(format.InvariantCultureFormat(values));
		}

		private void RegisterXBindTryGetDeclaration(string declaration)
		{
			CurrentScope.XBindTryGetMethodDeclarations.Add(declaration);
		}

		private void RegisterBackingField(string globalizedType, string name, Accessibility accessibility)
		{
			CurrentScope.BackingFields.Add(new BackingFieldDefinition(globalizedType, name, accessibility));
		}

		private string RegisterChildSubclass(string name, XamlMemberDefinition owner, string returnType)
		{
			return NamingHelper.AddUnique(CurrentScope.Subclasses, name, new Subclass(owner, returnType, GetDefaultBindMode()));
		}

		/// <summary>
		/// Register a sub-class to be generated for the current scope.
		/// </summary>
		/// <param name="name">
		/// The **suggested** name of the class.
		/// Be aware this class might not be directly accessible (might be generated nested into another class).
		/// **Don't use this name directly**, prefer to use the returned fullname instead.
		/// </param>
		/// <param name="build">Callback to write the content of the class.</param>
		/// <returns>The fullname of the generated class.</returns>
		private string RegisterChildSubclass(string name, Action<string, IIndentedStringBuilder> build)
		{
			var fullName = $"{CurrentScope.SubClassesRoot}.{name}";
			CurrentScope.SubclassBuilders.Add(writer => build(name, writer));

			return fullName;
		}

		private void BuildComplexPropertyValue(IIndentedStringBuilder writer, XamlMemberDefinition member, string? prefix, string? closureName = null, bool generateAssignation = true, ComponentDefinition? componentDefinition = null)
		{
			TryAnnotateWithGeneratorSource(writer);
			// Environment.NewLine rather than a hardcoded CRLF: the caller appends this through
			// AppendLineInvariantIndented, so this newline is the blank line that follows the statement
			// and it has to be the same one the rest of the file uses, or a Unix build ends up with a
			// file whose line endings are mixed.
			Func<string, string> formatLine = format => prefix + format + (!prefix.IsNullOrEmpty() ? ";" + Environment.NewLine : "");
			var postfix = !prefix.IsNullOrEmpty() ? ";" : "";

			var bindingNode = member.Objects.FirstOrDefault(o => o.Type.Name == "Binding");
			var bindNode = member.Objects.FirstOrDefault(o => o.Type.Name == "Bind");
			var templateBindingNode = member.Objects.FirstOrDefault(o => o.Type.Name == "TemplateBinding");
			var declaringType = FindType(member.Member.DeclaringType);
			if (_metadataHelper.FindEventType(declaringType, member.Member.Name) is IEventSymbol eventSymbol)
			{
				GenerateInlineEvent(closureName, writer, member, eventSymbol, componentDefinition);
			}
			else
			{
				(IEnumerable<XamlMemberDefinition>?, IEnumerable<string>?) GetBindingOptions()
				{
					if (bindingNode != null)
					{
						return (bindingNode.Members, default);
					}
					if (bindNode != null)
					{
						return (
							bindNode.Members
								.Where(m => m.Member.Name != "_PositionalParameters" && m.Member.Name != "Path" && m.Member.Name != "BindBack"),
							new[] { bindNode.Members.Any(m => m.Member.Name == "Mode") ? "" : ("Mode = BindingMode." + GetDefaultBindMode()) }
						);
					}
					if (templateBindingNode != null)
					{
						return (
							templateBindingNode.Members,
							new[] { "RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent)" }
						);
					}

					return default;
				}

				var (bindingOptions, additionalOptions) = GetBindingOptions();
				if (bindingOptions != null)
				{
					TryAnnotateWithGeneratorSource(writer, suffix: "HasBindingOptions");
					var isDependencyProperty = IsDependencyProperty(declaringType, member.Member.Name);
					var isBindingType = SymbolEqualityComparer.Default.Equals(_metadataHelper.FindPropertyTypeByOwnerSymbol(declaringType, member.Member.Name), Generation.DataBindingSymbol.Value);
					var isOwnerDependencyObject = member.Owner != null && GetType(member.Owner.Type) is { } ownerType &&
						(
							(_xamlTypeToXamlTypeBaseMap.TryGetValue(ownerType, out var baseTypeSymbol) && IsType(FindType(baseTypeSymbol), Generation.DependencyObjectSymbol.Value)) ||
							IsType(ownerType, Generation.DependencyObjectSymbol.Value)
						);

					var bindingTarget = prefix?.TrimEnd('.') is { Length: > 0 } receiver ? receiver : "this";

					if (isDependencyProperty && TryGetPlainTemplateBindingPath() is { } templateBindingPath)
					{
						writer.AppendLineIndented($"{GlobalPrefix}Uno.UI.Helpers.MarkupHelper.SetTemplateBinding({bindingTarget}, {declaringType!.GetFullyQualifiedTypeIncludingGlobal()}.{member.Member.Name}Property, {templateBindingPath}){postfix}");
					}
					else if (isDependencyProperty)
					{
						var propertyOwner = declaringType;

						using (writer.Indent($"global::Microsoft.UI.Xaml.Data.BindingOperations.SetBinding({bindingTarget},", $"){postfix}"))
						{
							writer.AppendLineIndented($"{propertyOwner!.GetFullyQualifiedTypeIncludingGlobal()}.{member.Member.Name}Property,");
							WriteBinding(isTemplateBindingAttachedProperty: templateBindingNode is not null && IsAttachedProperty(declaringType, member.Member.Name));
						}
					}
					else if (isBindingType)
					{
						WriteBinding(isTemplateBindingAttachedProperty: false, prefix: $"{prefix}{member.Member.Name} = ");
						writer.AppendLineIndented(postfix);
					}
					else
					{
						// Binding by name on the host would silently target an unrelated property of the same name.
						if (declaringType is null
							&& member.Member.DeclaringType is { } unresolvedOwnerType
							&& member.Owner is { } hostObject
							&& FindType(hostObject.Type) is not null
							&& IsRelevantNamespace(member.Member.PreferredXamlNamespace)
							&& IsRelevantProperty(member.Member))
						{
							GenerateError(
								writer,
								$"Property '{unresolvedOwnerType.Name}.{member.Member.Name}' cannot be bound: the type '{unresolvedOwnerType.Name}' could not be found in '{unresolvedOwnerType.PreferredXamlNamespace}'",
								member);
						}

						var target = isOwnerDependencyObject ? bindingTarget : $"{bindingTarget}.GetDependencyObjectForXBind()";

						using (writer.Indent($"global::Uno.UI.Xaml.BindingHelper.SetBinding({target},", $"){postfix}"))
						{
							writer.AppendLineIndented($"\"{member.Member.Name}\",");
							WriteBinding(isTemplateBindingAttachedProperty: false);
						}
					}

					// The path literal of a {TemplateBinding} that sets nothing else, which a single helper call can express.
					string? TryGetPlainTemplateBindingPath()
					{
						if (templateBindingNode is null
							|| bindingOptions is null
							|| declaringType is null
							|| !UseMarkupHelpers
							|| bindingOptions.Any(x => IsCustomMarkupExtensionType(x.Objects.FirstOrDefault()?.Type) || x.Objects.Count > 0))
						{
							return null;
						}

						var setters = bindingOptions
							.SelectMany(x => BuildMemberPropertySetters(x, IsAttachedProperty(declaringType, member.Member.Name), null))
							.Where(x => !string.IsNullOrEmpty(x))
							.ToArray();

						const string pathPrefix = "Path = ";
						return setters.Length == 1 && setters[0].StartsWith(pathPrefix + "\"", StringComparison.Ordinal) && setters[0].EndsWith("\"", StringComparison.Ordinal)
							? setters[0].Substring(pathPrefix.Length)
							: null;
					}

					void WriteBinding(bool isTemplateBindingAttachedProperty, string? prefix = null)
					{
						writer.AppendLineIndented($"{prefix}new {XamlConstants.Types.Binding}()");

						var containsCustomMarkup = bindingOptions.Any(x => IsCustomMarkupExtensionType(x.Objects.FirstOrDefault()?.Type));
						var closure = containsCustomMarkup ? "___b" : default;
						var setters = bindingOptions
							.SelectMany(x => BuildMemberPropertySetters(x, isTemplateBindingAttachedProperty, closure))
							.Concat(additionalOptions ?? Array.Empty<string>())
							.Where(x => !string.IsNullOrEmpty(x))
							.ToArray();

						// members initialization
						if (setters.Length > 0)
						{
							if (containsCustomMarkup)
							{
								// for custom MarkupExtension, we need to pass the `Binding` to build its parser context:
								// new Binding().BindingApply(___b => { x = y,... })
								using var _ = writer.Indent();

								writer.AppendLineIndented($".BindingApply({closure} =>");
								using (writer.Indent("{", "})"))
								{
									foreach (var setter in setters)
									{
										writer.AppendLineIndented($"{closure}.{setter};");
									}

									writer.AppendLineIndented($"return {closure};");
								}
							}
							else
							{
								// using object initializers syntax:
								// new Binding() { x = y, ... }
								using (writer.Block())
								{
									foreach (var setter in setters)
									{
										writer.AppendLineIndented($"{setter},");
									}
								}
							}
						}

						foreach (var option in bindingOptions)
						{
							var themeResourceCandidate = option.Objects.FirstOrDefault();
							if (themeResourceCandidate?.Type is { PreferredXamlNamespace: XamlConstants.PresentationXamlXmlNamespace, Name: "ThemeResource" })
							{
								if (option.Member.Name == "TargetNullValue" && themeResourceCandidate.Members.FirstOrDefault().Value is string targetNullValueKey)
								{
									writer.AppendLineIndented($".ApplyTargetNullValueThemeResource(@\"{targetNullValueKey}\", {ParseContextPropertyAccess})");
								}
								else if (option.Member.Name == "FallbackValue" && themeResourceCandidate.Members.FirstOrDefault().Value is string fallbackValueKey)
								{
									writer.AppendLineIndented($".ApplyFallbackValueThemeResource(@\"{fallbackValueKey}\", {ParseContextPropertyAccess})");
								}
							}
						}

						// xbind initialization
						if (bindNode != null && !isBindingType)
						{
							var xBindEvalFunction = BuildXBindEvalFunction(member, bindNode);

							using var _ = writer.Indent();
							writer.AppendLineIndented(xBindEvalFunction);
						}
					}
				}

				(var resourceKey, var isThemeResourceExtension) = GetStaticResourceKey(member);

				if (resourceKey != null)
				{
					TryAnnotateWithGeneratorSource(writer, suffix: "HasResourceKey");

					if (IsDependencyProperty(declaringType, member.Member.Name))
					{
						var propertyOwner = declaringType;
						if (member.Owner is { } owner && !IsFrameworkElement(owner.Type))
						{
							if (_logicalScopeStack.FirstOrDefault(x => IsFrameworkElement(x.Object.Type)) is { } nearestFE)
							{
								var thisComponent = GetOrAddComponentForCurrentScope(owner);
								thisComponent.ResourceContext = GetOrAddComponentForCurrentScope(nearestFE.Object);
							}
						}

						var args = string.Join(", ", new string[]
						{
							closureName!,
							$"{propertyOwner!.GetFullyQualifiedTypeIncludingGlobal()}.{member.Member.Name}Property",
							$"\"{resourceKey}\"",
							$"isThemeResourceExtension: {(isThemeResourceExtension ? "true" : "false")}",
							$"isHotReloadSupported: {(_isHotReloadEnabled ? "true" : "false")}",
							$"context: {ParseContextPropertyAccess}",
						});
						writer.AppendLineInvariantIndented($"global::Uno.UI.ResourceResolverSingleton.Instance.ApplyResource({args});");
					}
					else if (IsAttachedProperty(member))
					{
						if (closureName == null)
						{
							throw new XamlGenerationException("A closure name is required for attached properties", member);
						}

						BuildSetAttachedProperty(writer, closureName, member, objectUid: "", isCustomMarkupExtension: false, propertyType: GetAttachedPropertyType(member));
					}
					else
					{
						// Load-time resolution isn't feasible for non-DPs, so we just set the Application-level value right away, and that's it.
						var rightSide = GetSimpleStaticResourceRetrieval(member);
						if (generateAssignation)
						{
							writer.AppendLineInvariantIndented(formatLine("{0} = {1}"), member.Member.Name, rightSide);
						}
						else
						{
							writer.AppendLineIndented(rightSide);
						}
					}
				}

				var customResourceResourceId = GetCustomResourceResourceId(member);
				if (customResourceResourceId != null)
				{
					var type = GetPropertyTypeByOwnerSymbol(declaringType!, member.Member.Name, member.LineNumber, member.LinePosition);
					var rightSide = GetCustomResourceRetrieval(customResourceResourceId, type.GetFullyQualifiedTypeIncludingGlobal());
					writer.AppendLineInvariantIndented("{0}{1} = {2};", prefix, member.Member.Name, rightSide);
				}
			}
		}

		/// <summary>
		/// Gets string to retrieve a CustomResource
		/// </summary>
		/// <param name="customResourceResourceId">The id set by the CustomResource markup</param>
		/// <param name="typeStr">The type expected to be returned</param>
		private static string GetCustomResourceRetrieval(object? customResourceResourceId, string typeStr)
		{
			return "global::Uno.UI.ResourceResolver.RetrieveCustomResource<{0}> (\"{1}\", null, null, null)".InvariantCultureFormat(typeStr, customResourceResourceId);
		}

		/// <summary>
		/// Looks for a XamlObjectDefinition from a {CustomResource resourceID} markup and returns resourceId if it exists, null otherwise
		/// </summary>
		private static object? GetCustomResourceResourceId(XamlMemberDefinition? member)
		{
			return member?.Objects.FirstOrDefault(o => o.Type.Name == "CustomResource")?.Members.FirstOrDefault()?.Value;
		}

		private string BuildXBindEvalFunction(XamlMemberDefinition member, XamlObjectDefinition bindNode)
		{
			_xBindCounter++;
			CurrentScope.XBindExpressions.Add(bindNode);

			// If a binding is inside a DataTemplate, the binding root in the case of an x:Bind is
			// the DataContext, not the control's instance.
			var (isInsideDataTemplate, dataTemplateObject) = IsMemberInsideDataTemplate(member.Owner);

			var pathMember = bindNode.Members.FirstOrDefault(m => m.Member.Name == "_PositionalParameters" || m.Member.Name == "Path");

			var rawFunction = XBindExpressionParser.RestoreSinglePath(pathMember?.Value?.ToString() ?? "");
			var propertyType = FindPropertyType(member.Member);

			// Apply replacements to avoid having issues with the XAML parser which does not
			// support quotes in positional markup extensions parameters.
			// Note that the UWP preprocessor does not need to apply those replacements as the x:Bind expressions
			// are being removed during the first phase and replaced by "connections".
			rawFunction = rawFunction
				?.Replace("x:False", "false")
				.Replace("x:True", "true")
				.Replace("{x:Null}", "null")
				.Replace("x:Null", "null")
				?? "";

			rawFunction = RewriteNamespaces(rawFunction);

			var modeMember = bindNode.Members.FirstOrDefault(m => m.Member.Name == "Mode")?.Value?.ToString() ?? GetDefaultBindMode();
			var rawBindBack = bindNode.Members.FirstOrDefault(m => m.Member.Name == "BindBack")?.Value?.ToString();
			var hasConverter = bindNode.Members.Any(m => m.Member.Name == "Converter");

			// Declared type of the source the value is written back to, passed as ConvertBack's targetType
			// (WinUI's compiler uses PathStep.ValueType, see BindAssignment.GetConverterExpression).
			string? convertBackTargetType = null;

			var sourceInstance = CurrentResourceOwner switch
			{
				null => "__that",
				_ when _scopeStack is { Count: 1 } => "__that",
				var owner => "__that." + owner
			};

			if (isInsideDataTemplate)
			{
				var dataTypeObject = FindMember(dataTemplateObject!, "DataType", XamlConstants.XamlXmlNamespace);

				// Check if this might be a static-only binding (no instance member access needed)
				// Static-only bindings don't require x:DataType because they don't access the DataContext
				if (dataTypeObject?.Value == null)
				{
					// Try parsing without a context type to see if it's a static-only binding
					var staticContextFunction = XBindExpressionParser.Rewrite("___tctx", rawFunction, null, _metadataHelper.Compilation.GlobalNamespace, isRValue: true, _xBindCounter, FindType, targetPropertyType: null);

					// Check if all properties are static (start with global::) or if there are no instance properties
					var hasInstanceProperties = staticContextFunction.Properties.Any(p => !p.StartsWith("global::", StringComparison.Ordinal));

					if (!hasInstanceProperties && !string.IsNullOrEmpty(rawFunction))
					{
						// This is a static-only binding - no x:DataType required
						if (staticContextFunction.MethodDeclaration is not null)
						{
							RegisterXBindTryGetDeclaration(staticContextFunction.MethodDeclaration);
						}

						// TwoWay binding to static properties is not supported
						if (modeMember == "TwoWay")
						{
							throw new XamlGenerationException("TwoWay binding to static properties is not supported", bindNode);
						}

						return $".BindingApply(___b => /*defaultBindMode{GetDefaultBindMode()}*/ global::Uno.UI.Xaml.BindingHelper.SetBindingXBindProvider(___b, null, ___ctx => ({staticContextFunction.Expression}), null))";
					}
					else
					{
						// Has instance properties but no x:DataType - throw the original error
						throw new XamlGenerationException("Unable to find x:DataType in enclosing DataTemplate", bindNode);
					}
				}

				var dataType = RewriteNamespaces(dataTypeObject.Value.ToString() ?? "");
				var dataTypeSymbol = GetType(dataType);

				var contextFunction = XBindExpressionParser.Rewrite("___tctx", rawFunction, dataTypeSymbol, _metadataHelper.Compilation.GlobalNamespace, isRValue: true, _xBindCounter, FindType, targetPropertyType: null);
				if (contextFunction.MethodDeclaration is not null)
				{
					RegisterXBindTryGetDeclaration(contextFunction.MethodDeclaration);
				}

				// Populate the property paths only if updateable bindings.
				// TODO: Properties is currently evaluated regardless of the mode. We just throw it out here.
				// Consider optimizing that.
				var propertyPaths = modeMember != "OneTime"
					? contextFunction.Properties
					: ImmutableArray<string>.Empty;

				var formattedPaths = propertyPaths
					.Where(p => !p.StartsWith("global::", StringComparison.Ordinal))  // Don't include paths that start with global:: (e.g. Enums)
					.Select(p => $"\"{p.Replace("\"", "\\\"")}\"");

				var pathsArray = formattedPaths.Any()
					? ", new [] {" + string.Join(", ", formattedPaths) + "}"
					: "";

				string buildBindBack()
				{
					if (modeMember == "TwoWay")
					{
						if (contextFunction.HasFunction)
						{
							if (!string.IsNullOrWhiteSpace(rawBindBack))
							{
								var bindBackValueType = GetXBindBackValueType(rawBindBack!, dataTypeSymbol);
								return $"(___ctx, __value) => {{ if(___ctx is {dataType} ___tctx) {{ ___tctx.{rawBindBack}(({bindBackValueType})__value); }} }}";
							}
							else
							{
								throw new XamlGenerationException($"Expected BindBack for '{rawFunction}'", bindNode);
							}
						}
						else
						{
							if (contextFunction.Properties.Length == 1)
							{
								var targetPropertyType = GetXBindPropertyPathType(contextFunction.Properties[0], dataTypeSymbol, bindNode).GetFullyQualifiedTypeIncludingGlobal();
								convertBackTargetType = hasConverter ? targetPropertyType : null;
								var contextFunctionLValue = XBindExpressionParser.Rewrite("___tctx", rawFunction, dataTypeSymbol, _metadataHelper.Compilation.GlobalNamespace, isRValue: false, _xBindCounter, FindType, targetPropertyType);
								if (contextFunctionLValue.MethodDeclaration is not null)
								{
									RegisterXBindTryGetDeclaration(contextFunctionLValue.MethodDeclaration);
									return $"(___ctx, __value) => {{ if(___ctx is {dataType} ___tctx) {{ {contextFunctionLValue.Expression}; }} }}";
								}
								else
								{
									return $"(___ctx, __value) => {{ if(___ctx is {dataType} ___tctx) {{ {contextFunctionLValue.Expression} = ({targetPropertyType})global::Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof({targetPropertyType}), __value); }} }}";
								}
							}
							else
							{
								throw new XamlGenerationException("Invalid x:Bind property path count (This should not happen)", bindNode);
							}
						}
					}
					else
					{
						return "null";
					}
				}

				var bindBack = buildBindBack();

				return $".BindingApply(___b => /*defaultBindMode{GetDefaultBindMode()}*/ global::Uno.UI.Xaml.BindingHelper.SetBindingXBindProvider(___b, null, ___ctx => ___ctx is {GetType(dataType).GetFullyQualifiedTypeIncludingGlobal()} ___tctx ? ({contextFunction.Expression}) : (false, default), {bindBack}{GetConvertBackTargetTypeArgument()} {pathsArray}))";
			}
			else
			{
				EnsureXClassName();

				var xBindSymbol = _xClassName.Symbol
					?? (Generation.AutoGeneratedCodeBehindFiles.TryGetValue(_fileDefinition.UniqueID, out var autoGenXBindType) ? autoGenXBindType : null);

				var rewrittenRValue = string.IsNullOrEmpty(rawFunction)
					? (MethodDeclaration: null, Expression: "(true, ___ctx)", Properties: ImmutableArray<string>.Empty, HasFunction: false)
					: XBindExpressionParser.Rewrite("___tctx", rawFunction, xBindSymbol, _metadataHelper.Compilation.GlobalNamespace, isRValue: true, _xBindCounter, FindType, targetPropertyType: null);

				if (rewrittenRValue.MethodDeclaration is not null)
				{
					RegisterXBindTryGetDeclaration(rewrittenRValue.MethodDeclaration);
				}

				string buildBindBack()
				{
					if (modeMember == "TwoWay")
					{
						if (rewrittenRValue.HasFunction)
						{
							if (!string.IsNullOrWhiteSpace(rawBindBack))
							{
								var bindBackValueType = GetXBindBackValueType(rawBindBack!, xBindSymbol);
								return $"(___tctx, __value) => {rawBindBack}(({bindBackValueType})__value)";
							}
							else
							{
								throw new XamlGenerationException($"Expected BindBack for x:Bind function '{rawFunction}'", bindNode);
							}
						}
						else
						{
							if (rewrittenRValue.Properties.Length == 1)
							{
								var targetPropertyType = GetXBindPropertyPathType(rewrittenRValue.Properties[0], rootType: null, bindNode).GetFullyQualifiedTypeIncludingGlobal();
								convertBackTargetType = hasConverter ? targetPropertyType : null;

								if (string.IsNullOrEmpty(rawFunction))
								{
									return $"(___ctx, __value) => {{ " +
										$"if(___ctx is {_xClassName} ___tctx) " +
										$"___ctx = ({targetPropertyType})global::Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof({targetPropertyType}), __value);" +
										$" }}";
								}

								var rewrittenLValue = XBindExpressionParser.Rewrite("___tctx", rawFunction, xBindSymbol, _metadataHelper.Compilation.GlobalNamespace, isRValue: false, _xBindCounter, FindType, targetPropertyType);
								if (rewrittenLValue.MethodDeclaration is not null)
								{
									RegisterXBindTryGetDeclaration(rewrittenLValue.MethodDeclaration);
									return $"(___ctx, __value) => {{ if(___ctx is {_xClassName} ___tctx) {rewrittenLValue.Expression}; }}";
								}
								else
								{
									return $"(___ctx, __value) => {{ " +
										$"if(___ctx is {_xClassName} ___tctx) " +
										$"{rewrittenLValue.Expression} = ({targetPropertyType})global::Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof({targetPropertyType}), __value);" +
										$" }}";
								}
							}
							else
							{
								throw new XamlGenerationException("Invalid x:Bind property path count (This should not happen)", bindNode);
							}
						}
					}
					else
					{
						return "null";
					}
				}

				var bindFunction = $"___ctx is {_xClassName} ___tctx ? ({rewrittenRValue.Expression}) : (false, default)";

				// Populate the property paths only if updateable bindings.
				// TODO: Properties is currently evaluated regardless of the mode. We just throw it out here.
				// Consider optimizing that.
				var propertyPaths = modeMember != "OneTime"
					? rewrittenRValue.Properties
					: ImmutableArray<string>.Empty;

				var formattedPaths = propertyPaths
					.Where(p => !p.StartsWith("global::", StringComparison.Ordinal))  // Don't include paths that start with global:: (e.g. Enums)
					.Select(p => $"\"{p.Replace("\"", "\\\"")}\"");

				var pathsArray = formattedPaths.Any()
					? ", new [] {" + string.Join(", ", formattedPaths) + "}"
					: "";

				var bindBack = buildBindBack();

				return $".BindingApply({sourceInstance}, (___b, ___t) =>  /*defaultBindMode{GetDefaultBindMode()} {rawFunction}*/ global::Uno.UI.Xaml.BindingHelper.SetBindingXBindProvider(___b, ___t, ___ctx => {bindFunction}, {bindBack}{GetConvertBackTargetTypeArgument()} {pathsArray}))";
			}

			string GetConvertBackTargetTypeArgument()
				=> convertBackTargetType is null ? "" : $", typeof({convertBackTargetType})";

			// WinUI rejects a Converter on a function binding; Uno supports it, so ConvertBack targets
			// the BindBack parameter type, which is also what the converted value gets cast to.
			string? GetXBindBackValueType(string bindBack, ITypeSymbol? rootType)
			{
				if (hasConverter && FindXBindBackParameterType(bindBack, rootType) is { } parameterType)
				{
					return convertBackTargetType = parameterType.GetFullyQualifiedTypeIncludingGlobal();
				}

				return propertyType?.ToString();
			}
		}

		private static ITypeSymbol? FindXBindBackParameterType(string bindBack, ITypeSymbol? rootType)
		{
			var parts = bindBack.Split('.');
			var ownerType = rootType;

			for (var i = 0; i < parts.Length - 1 && ownerType is not null; i++)
			{
				ownerType = ownerType.TryGetPropertyOrFieldType(parts[i]);
			}

			var candidates = ownerType
				.GetAllMembersWithName(parts[parts.Length - 1])
				.OfType<IMethodSymbol>()
				.Where(m => m.Parameters.Length == 1 && !m.IsOverride)
				.ToArray();

			return candidates.Length == 1 ? candidates[0].Parameters[0].Type : null;
		}

		private ITypeSymbol GetXBindPropertyPathType(string propertyPath, INamedTypeSymbol? rootType, IXamlLocation location)
		{
			ITypeSymbol currentType = rootType
				?? _xClassName?.Symbol
				?? (Generation.AutoGeneratedCodeBehindFiles.TryGetValue(_fileDefinition.UniqueID, out var autoGenType) ? autoGenType : null)
				?? throw new XamlGenerationException($"Unable to find type {_xClassName}", location);

			var parts = propertyPath.Split('.');

			for (int i = 0; i < parts.Length; i++)
			{
				var part = parts[i];
				var isIndexer = false;
				if (part.IndexOf('[') is int indexOfIndexer && indexOfIndexer > 0)
				{
					isIndexer = true;
					part = part.Substring(0, indexOfIndexer);
				}

				if (currentType.TryGetPropertyOrFieldType(part) is ITypeSymbol partType)
				{
					currentType = partType;
				}
				else if (i == 0 && FindSubElementByName(_fileDefinition.Objects.First(), part) is XamlObjectDefinition elementByName)
				{
					currentType = GetType(elementByName.Type);

					if (currentType == null)
					{
						throw new XamlGenerationException($"Unable to find member '{part}' on type '{elementByName.Type}'", location);
					}
				}
				else
				{
					// We can't find the type. It could be something that is source-generated, or it could be a user error.
					// For source-generated members, it's not possible to reliably get this information due to https://github.com/dotnet/roslyn/issues/57239
					// However, we do a best effort to handle the common scenario, which is code generated by CommunityToolkit.Mvvm.
					if (!TryFindThirdPartyType(currentType, part, out var thirdPartyType))
					{
						throw new XamlGenerationException($"Unable to find member '{part}' on type '{currentType}'", location);
					}
					else
					{
						currentType = thirdPartyType;
					}
				}

				if (isIndexer)
				{
					currentType = currentType.GetMembers().OfType<IPropertySymbol>().FirstOrDefault(p => p.IsIndexer).Type;
				}
			}

			return currentType;
		}

		private bool TryFindThirdPartyType(
			ITypeSymbol type,
			string memberName,
			[NotNullWhen(true)] out ITypeSymbol? thirdPartyType)
		{
			foreach (var typeProvider in Generation.TypeProviders)
			{
				if (typeProvider.TryGetType(type, memberName) is { } foundType)
				{
					thirdPartyType = foundType;
					return true;
				}
			}

			thirdPartyType = null;
			return false;
		}

		private string RewriteNamespaces(string xamlString)
		{
			foreach (var ns in _fileDefinition.Namespaces)
			{
				xamlString = ReplaceNamespace(xamlString, ns);
			}

			return xamlString;

			// This is a performance-sensitive code. It used to be using Regex and was improved to avoid Regex.
			// It might be possible to improve it further, but that seems to do the job for now.
			// We can optimize further if future performance measures shows it being problematic.
			// What this method does is:
			// Given a xamlString like "muxc:SomeControl", converts it to Microsoft.UI.Xaml.Controls.SomeControl.
			// Note that the given xamlString can be a more complex expression involving multiple namespaces.
			static string ReplaceNamespace(string xamlString, NamespaceDeclaration ns)
			{
				// Note: The call xamlString.IndexOf($"{ns.Prefix}:", StringComparison.Ordinal) can be replaced with xamlString.IndexOf(ns.Prefix)
				// followed by a separate check for ":" character. This will save a string allocation.
				// But for now, we keep it as is. We can always revisit if it shows performance issues.
				if (ns.Namespace.StartsWith("using:", StringComparison.Ordinal))
				{
					while (xamlString.Length > ns.Prefix.Length)
					{
						var index = xamlString.IndexOf($"{ns.Prefix}:", StringComparison.Ordinal);
						if (index == 0 || (index > 0 && !char.IsLetterOrDigit(xamlString[index - 1])))
						{
							var nsGlobalized = ns.Namespace.Replace("using:", "global::");

							// following is the equivalent of "string.Concat(xamlString.Substring(0, index), nsGlobalized, ".", xamlString.Substring(index + ns.Prefix.Length + 1))"
							// but in a way that allocates less memory.
							var newLength = xamlString.Length + nsGlobalized.Length - ns.Prefix.Length;
							xamlString = StringExtensions.Create(newLength, (xamlString, index, nsGlobalized, ns.Prefix), static (span, state) =>
							{
								var (xamlString, index, nsGlobalized, nsPrefix) = state;
								var copiedLengthSoFar = 0;

								xamlString.AsSpan().Slice(0, index).CopyTo(span.Slice(copiedLengthSoFar));
								copiedLengthSoFar += index;

								nsGlobalized.AsSpan().CopyTo(span.Slice(copiedLengthSoFar));
								copiedLengthSoFar += nsGlobalized.Length;

								span[copiedLengthSoFar] = '.';
								copiedLengthSoFar++;

								xamlString.AsSpan().Slice(index + nsPrefix.Length + 1).CopyTo(span.Slice(copiedLengthSoFar));
							});

						}
						else
						{
							break;
						}
					}

					return xamlString;
				}
				else if (ns.Namespace == XamlConstants.XamlXmlNamespace)
				{
					while (xamlString.Length > ns.Prefix.Length)
					{
						var index = xamlString.IndexOf($"{ns.Prefix}:", StringComparison.Ordinal);
						if (index == 0 || (index > 0 && !char.IsLetterOrDigit(xamlString[index - 1])))
						{
							const string nsGlobalized = "global::System.";

							// following is the equivalent of "string.Concat(xamlString.Substring(0, index), nsGlobalized, xamlString.Substring(index + ns.Prefix.Length + 1))"
							// but in a way that allocates less memory.
							var newLength = xamlString.Length + nsGlobalized.Length - ns.Prefix.Length - 1;
							xamlString = StringExtensions.Create(newLength, (xamlString, index, ns.Prefix), static (span, state) =>
							{
								var (xamlString, index, nsPrefix) = state;
								var copiedLengthSoFar = 0;

								xamlString.AsSpan().Slice(0, index).CopyTo(span.Slice(copiedLengthSoFar));
								copiedLengthSoFar += index;

								nsGlobalized.AsSpan().CopyTo(span.Slice(copiedLengthSoFar));
								copiedLengthSoFar += nsGlobalized.Length;

								xamlString.AsSpan().Slice(index + nsPrefix.Length + 1).CopyTo(span.Slice(copiedLengthSoFar));
							});
						}
						else
						{
							break;
						}
					}

					return xamlString;
				}
				else
				{
					return xamlString;
				}
			}
		}

		private string GetDefaultBindMode() => _currentDefaultBindMode.Peek();

		private IEnumerable<string> BuildMemberPropertySetters(XamlMemberDefinition m, bool isTemplateBindingAttachedProperty, string? closure = null)
		{
			if (IsCustomMarkupExtensionType(m.Objects.FirstOrDefault()?.Type))
			{
				// If the member contains a custom markup extension, build the inner part first
				var propertyValue = GetCustomMarkupExtensionValue(m, closure);
				yield return "{0} = {1}".InvariantCultureFormat(m.Member.Name, propertyValue);
			}
			else
			{
				var memberName = m.Member.Name == "_PositionalParameters" ? "Path" : m.Member.Name;
				var value = BuildBindingOption(m, FindPropertyType(m.Member), isTemplateBindingAttachedProperty);

				if (memberName == "ElementName")
				{
					// ElementName is a string for WinUI parity; ElementNameSubject is the Uno-only seam routing
					// the late binding. Both are assigned so assemblies compiled against this version keep
					// resolving once the subject becomes optional. With the property-element syntax the name
					// sits on an inner member rather than on the value.
					var elementName = m.Value?.ToString()
						?? m.Objects.SingleOrDefault()?.Members?.SingleOrDefault()?.Value?.ToString();

					yield return "ElementName = \"{0}\"".InvariantCultureFormat(elementName);
					yield return "ElementNameSubject = {0}".InvariantCultureFormat(value);
				}
				else
				{
					yield return "{0} = {1}".InvariantCultureFormat(memberName, value);
				}
			}
		}

		private string GetCustomMarkupExtensionValue(XamlMemberDefinition member, string? target = null, string? resourceOwner = null)
		{
			// Get the type of the custom markup extension
			var markup = member
				.Objects
				.Select(x => new { Value = x, Symbol = GetMarkupExtensionType(x.Type) })
				.FirstOrDefault(x => x.Symbol != null);
			if (markup == null)
			{
				throw new XamlGenerationException($"Unable to find markup extension type '{member.Objects.FirstOrDefault()?.Type}'", member);
			}

			var property = FindProperty(member);
			var declaringType = property?.ContainingType;
			var propertyType = property?.FindDependencyPropertyType(unwrapNullable: false);

			if (declaringType == null || propertyType == null)
			{
				return string.Empty;
			}

			// Get the full globalized names
			var globalized = new
			{
				MarkupType = markup.Symbol!.GetFullyQualifiedTypeIncludingGlobal(),
				MarkupHelper = $"global::{XamlConstants.Types.MarkupHelper}",
				IMarkupExtensionOverrides = $"global::{XamlConstants.Types.IMarkupExtensionOverrides}",
				XamlBindingHelper = $"global::{XamlConstants.Types.MarkupXamlBindingHelper}",
				PvtpDeclaringType = declaringType.GetFullyQualifiedTypeIncludingGlobal(),
				PvtpType = propertyType.GetFullyQualifiedTypeIncludingGlobal(),
			};

			// Build a string of all its properties
			var properties = markup.Value
				.Members
				.Select(m =>
				{
					var propertyType = markup.Symbol.GetPropertyWithName(m.Member.Name)?.Type as INamedTypeSymbol;
					var resourceName = GetSimpleStaticResourceRetrieval(m, propertyType);
					var value = resourceName ??
						(HasCustomMarkupExtension(m)
							? GetCustomMarkupExtensionValue(m, target, resourceOwner)
							: BuildLiteralValue(m, propertyType: propertyType, owner: member));

					return "{0} = {1}".InvariantCultureFormat(m.Member.Name, value);
				})
				.JoinBy(", ");
			var markupInitializer = !properties.IsNullOrEmpty() ? $" {{ {properties} }}" : "()";

			var thatCurrentResourceOwnerName = resourceOwner switch
			{
				not null => resourceOwner,
				null when CurrentResourceOwner is { } owner => owner,
				_ => "this"
			};

			// Build the parser context for ProvideValue(IXamlServiceProvider)
			var providerDetails = new string[]
			{
				// CreateParserContext(object? target, Type propertyDeclaringType, string propertyName, Type propertyType, object rootObject)
				target ?? "null",
				$"typeof({globalized.PvtpDeclaringType})",
				$"\"{member.Member.Name}\"",
				$"typeof({globalized.PvtpType})",
				// the ResourceOwner for an ResDict is the RD's singleton instance, not the RD itself
				$"({thatCurrentResourceOwnerName} as object as {DictionaryProviderInterfaceName})?.GetResourceDictionary() ?? (object){thatCurrentResourceOwnerName}",
			};
			var provider = $"{globalized.MarkupHelper}.CreateParserContext({providerDetails.JoinBy(", ")})";

			var provideValue = $"(({globalized.IMarkupExtensionOverrides})new {globalized.MarkupType}{markupInitializer}).ProvideValue({provider})";
			var unwrappedPropertyType = propertyType.IsNullable(out var nullableInnerType) ? nullableInnerType as INamedTypeSymbol : propertyType;
			if (IsImplementingInterface(unwrappedPropertyType, Generation.IConvertibleSymbol.Value))
			{
				provideValue = $"{globalized.XamlBindingHelper}.ConvertValue(typeof({globalized.PvtpType}), {provideValue})";
			}
			var unboxed = $"({globalized.PvtpType}){provideValue}";

			return unboxed;
		}

		private (bool isInside, XamlObjectDefinition? xamlObject) IsMemberInsideDataTemplate(XamlObjectDefinition? xamlObject)
			=> IsMemberInside(xamlObject, "DataTemplate");

		private (bool isInside, XamlObjectDefinition? xamlObject) IsMemberInsideFrameworkTemplate(XamlObjectDefinition? xamlObject) =>
			FrameworkTemplateTypes
				.Select(n => IsMemberInside(xamlObject, n))
				.FirstOrDefault(n => n.isInside);

		private (bool isInside, XamlObjectDefinition? xamlObject) IsMemberInsideResourceDictionary(XamlObjectDefinition xamlObject, int? maxDepth = 1)
			=> IsMemberInside(xamlObject, "ResourceDictionary", maxDepth: maxDepth);

		/// <summary>
		/// Returns true when <paramref name="definition"/> is a direct child of a ResourceDictionary,
		/// either an explicit &lt;ResourceDictionary&gt; parent or an implicit one exposed via a typed
		/// property (e.g. &lt;Page.Resources&gt;).
		/// </summary>
		private bool IsDirectChildOfResourceDictionary(XamlObjectDefinition definition)
		{
			if (definition.Owner?.Type?.Name is "ResourceDictionary")
			{
				return true;
			}

			// Implicit ResourceDictionary: the definition lives inside a member whose property type
			// is ResourceDictionary (e.g. FrameworkElement.Resources, Application.Resources).
			// We check the XAML member type name first; if unresolved in the schema context, fall
			// back to checking the well-known "Resources" property name which is always ResourceDictionary.
			return definition.Owner?.Members.Any(m =>
				m.Objects.Contains(definition) &&
				(m.Member.Type?.Name is "ResourceDictionary" || m.Member.Name == "Resources")
			) is true;
		}

		private static (bool isInside, XamlObjectDefinition? xamlObject) IsMemberInside(XamlObjectDefinition? xamlObject, string typeName, int? maxDepth = null)
		{
			if (xamlObject == null)
			{
				return (false, null);
			}

			int depth = 0;
			do
			{
				if (xamlObject.Type?.Name == typeName)
				{
					return (true, xamlObject);
				}

				xamlObject = xamlObject.Owner;
			}
			while (xamlObject != null && (maxDepth == null || ++depth <= maxDepth));

			return (false, null);
		}

		/// <summary>
		/// Gets the key referred to by a StaticResourceExtension or ThemeResourceExtension.
		/// </summary>
		/// <param name="member">The StaticResourceExtension or ThemeResourceExtension member</param>
		/// <returns>(Key referred to, true if ThemeResource)</returns>
		private (string? key, bool isThemeResourceExtension) GetStaticResourceKey(XamlMemberDefinition member)
		{
			var staticResourceNode = member.Objects.FirstOrDefault(o => o.Type.Name == "StaticResource");
			var themeResourceNode = member.Objects.FirstOrDefault(o => o.Type.Name == "ThemeResource");

			var staticResourcePath = staticResourceNode?.Members.First().Value?.ToString();
			var themeResourcePath = themeResourceNode?.Members.First().Value?.ToString();

			return (staticResourcePath ?? themeResourcePath, themeResourceNode != null);
		}

		/// <summary>
		/// Returns code for simple initialization-time retrieval for StaticResource/ThemeResource markup.
		/// </summary>
		private string? GetSimpleStaticResourceRetrieval(XamlMemberDefinition member, INamedTypeSymbol? targetPropertyType = null)
		{
			//Both ThemeResource and StaticResource use the same lookup mechanism
			var resourcePath = GetStaticResourceKey(member).key;

			if (resourcePath == null)
			{
				return null;
			}
			else
			{
				targetPropertyType = targetPropertyType ?? FindPropertyType(member.Member);

				// If the property Type is attributed with the CreateFromStringAttribute
				if (IsXamlTypeConverter(targetPropertyType))
				{
					// We expect the resource to be a string if we're applying the CreateFromStringAttribute
					var memberValue = GetSimpleStaticResourceRetrieval(targetPropertyType: Generation.StringSymbol.Value, resourcePath);

					// We must build the member value as a call to a "conversion" function
					var converterValue = BuildXamlTypeConverterLiteralValue(targetPropertyType, memberValue, includeQuotations: false, member);
					TryAnnotateWithGeneratorSource(ref converterValue);
					return converterValue;
				}

				var retrieval = GetSimpleStaticResourceRetrieval(targetPropertyType, resourcePath);
				TryAnnotateWithGeneratorSource(ref retrieval);
				return retrieval;
			}
		}

		/// <summary>
		/// Returns code for simple initialization-time retrieval for StaticResource/ThemeResource markup.
		/// </summary>
		private string GetSimpleStaticResourceRetrieval(INamedTypeSymbol? targetPropertyType, string? keyStr)
		{
			targetPropertyType = targetPropertyType ?? Generation.ObjectSymbol.Value;

			var targetPropertyFQT = targetPropertyType.GetFullyQualifiedTypeIncludingGlobal();

			// An untyped lookup needs no type to check the resource against.
			var staticRetrieval = UseMarkupHelpers && SymbolEqualityComparer.Default.Equals(targetPropertyType, Generation.ObjectSymbol.Value)
				? $"({targetPropertyFQT})global::Uno.UI.ResourceResolverSingleton.Instance.ResolveResourceStatic(\"{keyStr}\", {ParseContextPropertyAccess})"
				: $"({targetPropertyFQT})global::Uno.UI.ResourceResolverSingleton.Instance.ResolveResourceStatic(" +
					$"\"{keyStr}\", typeof({targetPropertyFQT}), context: {ParseContextPropertyAccess})";
			TryAnnotateWithGeneratorSource(ref staticRetrieval);
			return staticRetrieval;
		}

		/// <summary>
		/// Get the retrieval key associated with the given resource key, if one exists, otherwise null.
		/// </summary>
		private string? GetResourceDictionaryInitializerName(string keyStr)
		{
			if (_topLevelQualifiedKeys.TryGetValue((_themeDictionaryCurrentlyBuilding, keyStr), out var qualifiedKey))
			{
				return qualifiedKey;
			}

			return null;
		}

		private INamedTypeSymbol FindUnderlyingType(INamedTypeSymbol propertyType)
		{
			return (propertyType.IsNullable(out var underlyingType) && underlyingType is INamedTypeSymbol underlyingNamedType) ? underlyingNamedType : propertyType;
		}

		private string BuildLiteralValue(INamedTypeSymbol propertyType, bool isTemplateBindingAttachedProperty, string? memberValue, XamlMemberDefinition owner, string memberName = "", string objectUid = "")
		{
			var literalValue = Inner();
			TryAnnotateWithGeneratorSource(ref literalValue);
			return literalValue;

			string GetMemberValue()
			{
				if (string.IsNullOrWhiteSpace(memberValue))
				{
					throw new XamlGenerationException($"The property value is invalid for {memberName} of type {propertyType.Name}", owner);
				}

				return memberValue!;
			}

			string Inner()
			{
				if (IsLocalizedString(propertyType, objectUid))
				{
					var resourceValue = BuildLocalizedResourceValue(FindType(owner.Member.DeclaringType), memberName, objectUid);

					if (resourceValue != null)
					{
						return resourceValue;
					}
				}

				// If the property Type is attributed with the CreateFromStringAttribute
				if (IsXamlTypeConverter(propertyType))
				{
					// We must build the member value as a call to a "conversion" function
					return BuildXamlTypeConverterLiteralValue(propertyType, GetMemberValue(), includeQuotations: true, owner);
				}

				propertyType = FindUnderlyingType(propertyType);
				switch (propertyType.SpecialType)
				{
					case SpecialType.System_Int32:
						// UWP ignores everything starting from a space. So `5 6 7` is a valid int value and it's "5".
						return IgnoreStartingFromFirstSpaceIgnoreLeading(GetMemberValue());
					case SpecialType.System_Int64:
					case SpecialType.System_Int16:
					case SpecialType.System_Byte:
						// UWP doesn't ignore spaces here.
						return GetMemberValue();
					case SpecialType.System_Single:
					case SpecialType.System_Double:
						// WinUI (CDouble::CreateCValue) parses an empty or whitespace-only value as 0.
						return string.IsNullOrWhiteSpace(memberValue)
							? GetFloatingPointLiteral("0", propertyType, owner, owner)
							: GetFloatingPointLiteral(memberValue!, propertyType, owner, owner);
					case SpecialType.System_String:
						return "\"" + DoubleEscape(memberValue) + "\"";
					case SpecialType.System_Boolean:
						return bool.Parse(GetMemberValue()).ToString().ToLowerInvariant();
				}

				var propertyTypeWithoutGlobal = propertyType.GetFullyQualifiedTypeExcludingGlobal();
				switch (propertyTypeWithoutGlobal)
				{
					case XamlConstants.Types.DependencyProperty:
						return BuildDependencyProperty(GetMemberValue(), owner);

					case XamlConstants.Types.RoutedEvent:
						return BuildRoutedEvent(GetMemberValue(), owner);

					case XamlConstants.Types.Brush:
					case XamlConstants.Types.SolidColorBrush:
						return BuildBrush(GetMemberValue());

					case XamlConstants.Types.Thickness:
						return BuildThickness(GetMemberValue(), owner);

					case XamlConstants.Types.CornerRadius:
						return BuildCornerRadius(GetMemberValue(), owner);

					case XamlConstants.Types.FontFamily:
						return $@"new global::{propertyTypeWithoutGlobal}(""{memberValue}"")";

					case XamlConstants.Types.FontWeight:
						return BuildFontWeight(GetMemberValue());

					case XamlConstants.Types.GridLength:
						return BuildGridLength(GetMemberValue(), owner);

					case "UIKit.UIColor":
						return BuildColor(GetMemberValue());

					case "Windows.UI.Color":
						return BuildColor(GetMemberValue());

					case "Android.Graphics.Color":
						return BuildColor(GetMemberValue());

					case "System.Uri":
						var uriValue = GetMemberValue();
						return $"new System.Uri({RewriteUri(uriValue, isImageSourceProperty: false)}, global::System.UriKind.RelativeOrAbsolute)";

					case "System.Type":
						return $"typeof({GetType(GetMemberValue(), owner?.Owner).GetFullyQualifiedTypeIncludingGlobal()})";

					case XamlConstants.Types.Geometry:
						return $"@\"{memberValue}\"";

					case XamlConstants.Types.KeyTime:
						return ParseTimeSpan(GetMemberValue());

					case XamlConstants.Types.Duration:
						return $"new Duration({ParseTimeSpan(GetMemberValue())})";

					case "System.TimeSpan":
						return ParseTimeSpan(GetMemberValue());

					case "System.Drawing.Point":
						return "new System.Drawing.Point(" + memberValue + ")";

					case "Microsoft.UI.Xaml.Media.CacheMode":
						return ParseCacheMode(GetMemberValue(), owner);

					case "System.Drawing.PointF":
						return "new System.Drawing.PointF(" + AppendFloatSuffix(GetMemberValue()) + ")";

					case "System.Drawing.Size":
						return "new System.Drawing.Size(" + SplitAndJoin(memberValue, "Size") + ")";

					case "Windows.Foundation.Size":
						return "new Windows.Foundation.Size(" + SplitAndJoin(memberValue, "Size") + ")";

					case "Microsoft.UI.Xaml.Media.Matrix":
						return "new Microsoft.UI.Xaml.Media.Matrix(" + SplitAndJoin(memberValue, "Matrix") + ")";

					case "Windows.Foundation.Point":
						return "new Windows.Foundation.Point(" + SplitAndJoin(memberValue, "Point") + ")";

					case "System.Numerics.Vector2":
						return "new global::System.Numerics.Vector2(" + SplitAndJoin(memberValue, "Vector2") + ")";

					case "System.Numerics.Vector3":
						return "new global::System.Numerics.Vector3(" + SplitAndJoin(memberValue, "Vector3") + ")";

					case "Microsoft.UI.Xaml.Input.InputScope":
						return "new global::Microsoft.UI.Xaml.Input.InputScope { Names = { new global::Microsoft.UI.Xaml.Input.InputScopeName { NameValue = global::Microsoft.UI.Xaml.Input.InputScopeNameValue." + memberValue + "} } }";

					case "UIKit.UIImage":
						var imageValue = GetMemberValue();
						if (imageValue.StartsWith(XamlConstants.BundleResourcePrefix, StringComparison.InvariantCultureIgnoreCase))
						{
							return "UIKit.UIImage.FromBundle(\"" + imageValue.Substring(XamlConstants.BundleResourcePrefix.Length, imageValue.Length - XamlConstants.BundleResourcePrefix.Length) + "\")";
						}
						return imageValue;

					case "Microsoft.UI.Xaml.Controls.IconElement":
						return "new Microsoft.UI.Xaml.Controls.SymbolIcon { Symbol = Microsoft.UI.Xaml.Controls.Symbol." + memberValue + "}";

					case "Windows.Media.Playback.IMediaPlaybackSource":
						return "Windows.Media.Core.MediaSource.CreateFromUri(new Uri(\"" + memberValue + "\"))";

					case "Microsoft.UI.Xaml.Media.ImageSource":
						return RewriteUri(memberValue, isImageSourceProperty: true);

					case "Microsoft.UI.Xaml.TargetPropertyPath":
						return BuildTargetPropertyPath(GetMemberValue(), owner);
				}

				var isEnum = propertyType.TypeKind == TypeKind.Enum;
				if (isEnum)
				{
					var value = GetMemberValue();
					var isEnumSigned = propertyType.EnumUnderlyingType!.SpecialType switch
					{
						// CS1008 Type byte, sbyte, short, ushort, int, uint, long, or ulong expected
						SpecialType.System_Byte => false,
						SpecialType.System_SByte => true,
						SpecialType.System_Int16 => true,
						SpecialType.System_UInt16 => false,
						SpecialType.System_Int32 => true,
						SpecialType.System_UInt32 => false,
						SpecialType.System_Int64 => true,
						SpecialType.System_UInt64 => false,

						_ => throw new XamlGenerationException($"The enum underlying type '{propertyType.EnumUnderlyingType}' is not expected", owner),
					};

					var definedFlags = propertyType.GetFields().Select(field => field.Name).ToArray();
					var flags = value.Split(',')
						.Select(x => x.Trim())
						.Select(x => new
						{
							Text = x,
							DefinedName = definedFlags.FirstOrDefault(y => y.Equals(x, StringComparison.OrdinalIgnoreCase)),
							IsValidNumeric = x.SkipWhile((c, i) => isEnumSigned && i == 0 && c == '-').All(char.IsNumber),
						})
						.ToArray();

					// FIXME: UWP throws on undefined numerical value for some enum type like <StackPanel Orientation="2" />, but not on some others (eg: user-defined enums)".
					// Setting the same Orientation to 2 in code behind is fine however...
					// Given the logic is not well understood, we are ignoring this behavior here.
					if (flags.Any(x => x.DefinedName == null && !x.IsValidNumeric))
					{
						throw new XamlGenerationException($"Failed to create a '{propertyTypeWithoutGlobal}' from the text '{value}'", owner);
					}

					var values = flags.Select(x => x.DefinedName is { }
						? $"global::{propertyTypeWithoutGlobal}.{x.DefinedName}" // x.Text may not be properly cased
						: $"(global::{propertyTypeWithoutGlobal})({x.Text})" // Parentheses are needed to cast negative value (CS0075)
					).ToArray();

					return string.Join("|", values);
				}

				var hasImplictToString = propertyType
					.GetMethodsWithName("op_Implicit")
					.Any(m => m.Parameters.FirstOrDefault().SelectOrDefault(p => p?.Type.SpecialType == SpecialType.System_String)
					);

				if (hasImplictToString

					// Can be an object (e.g. in case of Binding.ConverterParameter).
					|| propertyType.SpecialType == SpecialType.System_Object
				)
				{
					if (isTemplateBindingAttachedProperty)
					{
						return "\"(" + DoubleEscape(memberValue) + ")\"";
					}
					else
					{
						return "\"" + DoubleEscape(memberValue) + "\"";
					}
				}

				if (memberValue == null && propertyType.IsReferenceType)
				{
					return "null";
				}

				throw new XamlGenerationException($"Unable to convert '{memberValue}' to '{propertyType}'", owner);

				string? SplitAndJoin(string? value, string typeName)
				{
					if (value == null)
					{
						return null;
					}

					// Split the value by commas or whitespace and validate each component is a valid number
					var components = splitRegex.Split(value);
					foreach (var component in components)
					{
						var trimmed = component.Trim();
						if (!string.IsNullOrEmpty(trimmed) && !double.TryParse(trimmed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
						{
							AddError($"Invalid {typeName} value '{value}'. Each component must be a valid number", owner);
							return "0, 0";
						}
					}

					return splitRegex.Replace(value, ", ");
				}

				string RewriteUri(string? rawValue, bool isImageSourceProperty)
				{
					if (rawValue is not { Length: > 0 }
						|| !Uri.TryCreate(rawValue, UriKind.RelativeOrAbsolute, out var parsedUri)
						|| parsedUri.IsAbsoluteUri)
					{
						return ToVerbatimLiteral(rawValue ?? "");
					}

					// Measured on WinAppSDK 1.7: WinUI resolves a relative URI against the XAML file's
					// folder only where it lands in a BitmapImage, and rewrites every other one - including
					// an SvgImageSource reached through an ImageSource-typed property - to the MRT
					// local-resource form, a raw prefix concat rather than a base-URI resolution.
					//
					// Uno keeps every ImageSource-typed property, SvgImageSource.UriSource included, on the
					// ms-appx form. The two forms differ in how the sink resolves them, not in what they can
					// express: ms-appx is resolved as an asset path, so it carries the assembly prefix a
					// library's own assets need, while ms-resource is only understood by the mapping in
					// XamlFilePathHelper, which maps to the app root. Following WinUI here would leave a
					// library's svg assets unreachable, with no MRT to fall back on.
					if (isImageSourceProperty
						|| FindFirstConcreteAncestorType(owner?.Owner).Is(Generation.ImageSourceSymbol.Value))
					{
						var uriBase = rawValue.StartsWith("/", StringComparison.Ordinal)
							? "\"ms-appx:///\""
							: $"__baseUri_prefix_{_fileUniqueId}";

						return $"{uriBase} + {ToVerbatimLiteral(rawValue.TrimStart('/'))}";
					}

					return ToVerbatimLiteral(XamlFilePathHelper.MsResourceFilesPrefix + rawValue.TrimStart('/'));

					// A path is free to contain a backslash, which a regular literal would read as an escape.
					static string ToVerbatimLiteral(string value) => $"@\"{value.Replace("\"", "\"\"")}\"";
				}
			}
		}

		/// <summary>
		/// Finds the first ancestor type that is resolving to a known type (excluding _unknownContent members)
		/// </summary>
		private INamedTypeSymbol? FindFirstConcreteAncestorType(XamlObjectDefinition? objectDefinition)
		{
			while (objectDefinition is not null)
			{
				if (FindType(objectDefinition.Type) is { } type)
				{
					return type;
				}

				objectDefinition = objectDefinition.Owner;
			}

			return null;
		}

		private string? BuildLocalizedResourceValue(INamedTypeSymbol? owner, string memberName, string objectUid)
		{
			//windows 10 localization concat the xUid Value with the member value (Text, Content, Header etc...)
			string fullKey;

			if (owner != null && IsAttachedProperty(owner, memberName))
			{
				var declaringType = owner;
				var nsRaw = declaringType.ContainingNamespace.ToDisplayString();
				var type = declaringType.Name;

				fullKey = $"{objectUid}.[using:{nsRaw}]{type}.{memberName}";
			}
			else
			{
				fullKey = objectUid + "." + memberName;
			}

			if (_resourceDetailsCollection.FindByKey(fullKey) is { } resourceDetail)
			{
				var viewName = _isInsideMainAssembly
					? resourceDetail.FileName
					: resourceDetail.Assembly + "/" + resourceDetail.FileName;

				return $"global::Uno.UI.Helpers.MarkupHelper.GetResourceStringForXUid(\"{viewName}\", \"{RewriteResourceKeyName(resourceDetail.Key)}\")";
			}

			return null; // $"null /*{fullKeyWithLibrary}*/";
		}

		private StringBuilder _keyRewriteBuilder = new();
		private string RewriteResourceKeyName(string keyName)
		{
			var firstDotIndex = keyName.IndexOf('.');
			if (firstDotIndex != -1)
			{
				_keyRewriteBuilder.Clear();
				_keyRewriteBuilder.Append(keyName);

				_keyRewriteBuilder[firstDotIndex] = '/';

				return _keyRewriteBuilder.ToString();
			}

			return keyName;
		}

		private bool IsPropertyLocalized(XamlObjectDefinition obj, string propertyName)
		{
			var uid = GetObjectUid(obj);
			var isLocalized = uid != null && BuildLocalizedResourceValue(null, propertyName, uid) != null;

			return isLocalized;
		}

		private string ParseCacheMode(string memberValue, IXamlLocation location)
		{
			if (memberValue.Equals("BitmapCache", StringComparison.OrdinalIgnoreCase))
			{
				return "new global::Microsoft.UI.Xaml.Media.BitmapCache()";
			}

			throw new XamlGenerationException($"The '{memberValue}' cache mode is not supported", location);
		}

		/// <summary>
		/// Builds a template's visual state setter with a literal or <c>{ThemeResource}</c> value in one call.
		/// </summary>
		private bool TryBuildVisualStateSetter(IIndentedStringBuilder writer, XamlObjectDefinition setter)
		{
			if (!UseMarkupHelpers
				|| !CurrentScope.IsSubclass
				|| CurrentStyleTargetType is not null
				|| setter.Type.Name != "Setter"
				|| setter.Owner?.Type.Name != "VisualState"
				|| setter.Members.Count != 2
				|| FindMember(setter, "Target")?.Value is not string target
				|| FindMember(setter, "Value") is not { } valueMember
				|| !IsMemberInsideFrameworkTemplate(setter).isInside
				|| GetControlOwner(setter) is not { } ownerControl)
			{
				return false;
			}

			var separatorIndex = target.IndexOf(".", StringComparison.Ordinal);
			if (separatorIndex <= 0)
			{
				return false;
			}

			var elementName = target.Substring(0, separatorIndex);
			if (FindSubElementByName(ownerControl, elementName) is null)
			{
				return false;
			}

			var propertyName = RewriteAttachedPropertyPath(ParenthesizeBareAttachedProperty(target.Substring(separatorIndex + 1)));

			var targetArguments = $"this._{elementName}Subject, \"{propertyName}\"";

			if (valueMember.Objects.Count == 0 && valueMember.Value is string && FindPropertyType(valueMember.Member) != null)
			{
				writer.AppendIndented(
					$"{GlobalPrefix}Uno.UI.Helpers.MarkupHelper.CreateSetter({targetArguments}, {BuildLiteralValue(valueMember, propertyType: null, objectUid: "")}, __settings)");
				return true;
			}

			if (valueMember.Objects.Count == 1
				&& valueMember.Objects[0] is { Type.Name: "ThemeResource" } resource
				&& resource.Members.FirstOrDefault()?.Value is string { Length: > 0 } resourceKey)
			{
				writer.AppendIndented(
					$"{GlobalPrefix}Uno.UI.Helpers.MarkupHelper.CreateThemeResourceSetter({targetArguments}, \"{resourceKey}\", {ParseContextPropertyAccess}, __nameScope, __settings)");
				return true;
			}

			return false;
		}

		/// <summary>
		/// Builds a template's object animation that has a single discrete key frame in one call.
		/// </summary>
		private bool TryBuildObjectAnimation(IIndentedStringBuilder writer, XamlObjectDefinition animation)
		{
			if (!UseMarkupHelpers
				|| !CurrentScope.IsSubclass
				|| animation.Type.Name != "ObjectAnimationUsingKeyFrames"
				|| animation.Members.Count != 3
				|| !IsMemberInsideFrameworkTemplate(animation).isInside)
			{
				return false;
			}

			string? targetName = null, targetProperty = null;
			XamlObjectDefinition? keyFrame = null;
			foreach (var member in animation.Members)
			{
				var isStoryboardProperty = IsAttachedProperty(member) && member.Member.DeclaringType?.Name == "Storyboard";
				if (isStoryboardProperty && member.Member.Name == "TargetName" && member.Value is string name)
				{
					targetName = name;
				}
				else if (isStoryboardProperty && member.Member.Name == "TargetProperty" && member.Value is string property)
				{
					targetProperty = property;
				}
				else if (member.Objects.Count == 1 && member.Objects[0].Type.Name == "DiscreteObjectKeyFrame")
				{
					keyFrame = member.Objects[0];
				}
			}

			if (targetName is null
				|| targetProperty is null
				|| keyFrame is not { Members.Count: 2 }
				|| FindMember(keyFrame, "KeyTime") is not { Value: string } keyTimeMember
				|| FindMember(keyFrame, "Value") is not { } valueMember
				|| FindPropertyType(valueMember.Member) is null
				|| global::System.Text.RegularExpressions.Regex.Match(BuildLiteralValue(keyTimeMember), @"^global::System\.TimeSpan\.FromTicks\((\d+)") is not { Success: true } keyTime)
			{
				return false;
			}

			var arguments = $"_{targetName}Subject, \"{RewriteAttachedPropertyPath(targetName)}\", \"{RewriteAttachedPropertyPath(targetProperty)}\", {keyTime.Groups[1].Value}L";
			string call;

			if (valueMember.Objects.Count == 0 && valueMember.Value is string)
			{
				call = $"CreateObjectAnimation({arguments}, {BuildLiteralValue(valueMember, propertyType: null, objectUid: "")}, __settings)";
			}
			else if (valueMember.Objects.Count == 1
				&& valueMember.Objects[0] is { Type.Name: "ThemeResource" } resource
				&& resource.Members.FirstOrDefault()?.Value is string { Length: > 0 } resourceKey)
			{
				CurrentScope.HasTrackedComponents = true;
				call = $"CreateThemeResourceObjectAnimation({arguments}, \"{resourceKey}\", {ParseContextPropertyAccess}, __nameScope, __settings, ref __that.{TrackedComponentsField})";
			}
			else
			{
				return false;
			}

			CurrentScope.ReferencedElementNames.Add(targetName);
			writer.AppendIndented($"{GlobalPrefix}Uno.UI.Helpers.MarkupHelper.{call}");
			return true;
		}

		private const string TrackedComponentsField = "__trackedComponents";

		private string BuildTargetPropertyPath(string target, XamlMemberDefinition owner)
		{
			// https://learn.microsoft.com/en-us/uwp/api/windows.ui.xaml.setter.target?view=winrt-22621
			// The Setter.Target property can be used in either a Style or a VisualState, but in different ways.
			// - When used in a Style, the property that needs to be modified can be specified directly.
			// - When used in VisualState, the Target property must be given a TargetPropertyPath(dotted syntax with a target element and property explicitly specified).
			if (CurrentStyleTargetType is not null)
			{
				// Target is used in a style, so it defines the DP directly.
				return BuildDependencyProperty(target, owner);
			}

			var ownerControl = GetControlOwner(owner.Owner);
			if (ownerControl != null)
			{
				// This builds property setters for specified member setter.
				var separatorIndex = target.IndexOf(".", StringComparison.Ordinal);
				var elementName = target.Substring(0, separatorIndex);
				var targetElement = FindSubElementByName(ownerControl, elementName);
				if (targetElement != null)
				{
					var propertyName = ParenthesizeBareAttachedProperty(target.Substring(separatorIndex + 1));
					// Attached properties need to be expanded using the namespace, otherwise the resolution will be
					// performed at runtime at a higher cost.
					propertyName = RewriteAttachedPropertyPath(propertyName);
					return UseMarkupHelpers
						? $"{GlobalPrefix}Uno.UI.Helpers.MarkupHelper.CreateTargetPropertyPath(this._{elementName}Subject, \"{propertyName}\")"
						: $"new global::Microsoft.UI.Xaml.TargetPropertyPath(this._{elementName}Subject, \"{propertyName}\")";
				}
				else
				{
					return $"/* target element not found {elementName} */ null";
				}
			}

			// 500 - Internal XAML Code gen error
			throw new XamlGenerationException("GetControlOwner returned null", owner);
		}

		private static string? DoubleEscape(string? thisString)
		{
			//http://stackoverflow.com/questions/366124/inserting-a-tab-character-into-text-using-c-sharp
			return thisString
				?.Replace("\\", "\\\\")
				.Replace("\"", "\\\"")
				.Replace("\n", "\\n")
				.Replace("\r", "\\r")
				.Replace("\t", "\\t")
				.Replace("\u0085", "\\u0085")
				.Replace("\u2028", "\\u2028")
				.Replace("\u2029", "\\u2029");
		}

		private static string ParseTimeSpan(string memberValue)
		{
			var value = TimeSpan.Parse(memberValue, CultureInfo.InvariantCulture);

			return $"global::System.TimeSpan.FromTicks({value.Ticks} /* {memberValue} */)";
		}

		private string BuildGridLength(string memberValue, XamlMemberDefinition? owner = null)
		{
			try
			{
				var gridLength = Microsoft.UI.Xaml.GridLength.ParseGridLength(memberValue).FirstOrDefault();
				return $"new global::{XamlConstants.Types.GridLength}({gridLength.Value.ToStringInvariant()}f, global::{XamlConstants.Types.GridUnitType}.{gridLength.GridUnitType})";
			}
			catch (Exception) when (owner != null)
			{
				AddError($"Invalid GridLength value '{memberValue}', expected a number (e.g., '100'), 'Auto', or a star value (e.g., '2*')", owner);
				return $"new global::{XamlConstants.Types.GridLength}(0f, global::{XamlConstants.Types.GridUnitType}.Pixel)";
			}
		}

		private string BuildLiteralValue(XamlMemberDefinition member, INamedTypeSymbol? propertyType = null, XamlMemberDefinition? owner = null, string objectUid = "", bool isTemplateBindingAttachedProperty = false)
		{
			var literal = Inner();
			TryAnnotateWithGeneratorSource(ref literal);

			return literal;

			string Inner()
			{
				if (member.Objects.None())
				{
					var memberValue = member.Value?.ToString();

					var originalType = propertyType;

					propertyType = propertyType ?? FindPropertyType(member.Member);

					if (propertyType != null)
					{
						var s = BuildLiteralValue(propertyType, isTemplateBindingAttachedProperty, memberValue, owner ?? member, member.Member.Name, objectUid);
						return s;
					}
					else
					{
						throw new XamlGenerationException($"The property '{member.Owner?.Type?.Name}.{member.Member?.Name}' is unknown", member);
					}
				}
				else
				{
					var expression = member.Objects.First();

					if (expression.Type.Name == "StaticResource" || expression.Type.Name == "ThemeResource")
					{
						return GetSimpleStaticResourceRetrieval(propertyType, expression.Members.First().Value?.ToString());
					}
					else if (expression.Type.Name == "NullExtension")
					{
						return "null";
					}
					else
					{
						throw new XamlGenerationException($"MarkupExtension '{expression.Type.Name}' is not supported", member);
					}
				}
			}
		}

		private string BuildFontWeight(string memberValue)
		{
			var fontWeights = Generation.FontWeightsSymbol.Value;
			var fontWeight = fontWeights.GetProperties().FirstOrDefault(p => p.Name.Equals(memberValue, StringComparison.OrdinalIgnoreCase))?.Name;
			if (fontWeight is not null)
			{
				return $"global::{XamlConstants.Types.FontWeights}.{fontWeight}";
			}
			else if (ushort.TryParse(memberValue, out var numericWeightValue))
			{
				return $"new global::{XamlConstants.Types.FontWeight}() {{ Weight = {numericWeightValue.ToStringInvariant()} }}";
			}
			else
			{
				return $"global::{XamlConstants.Types.FontWeights}.Normal /* Warning {memberValue} is not supported on this platform */";
			}
		}

		private INamedTypeSymbol? GetDependencyPropertyTypeForSetter(string property)
		{
			property = property.Trim('(', ')');
			// Handle attached properties
			var isAttachedProperty = property.Contains(".");
			if (isAttachedProperty)
			{
				var separatorIndex = property.IndexOf('.');

				var target = property.Remove(separatorIndex);
				property = property.Substring(separatorIndex + 1);
				var type = FindType(target);
				return _metadataHelper.GetAttachedPropertyType(type!, property);
			}

			return _metadataHelper.FindPropertyTypeByOwnerSymbol(CurrentStyleTargetType, property);
		}

		private string BuildDependencyProperty(string property, IXamlLocation location)
		{
			property = property.Trim('(', ')');
			// Handle attached properties
			var isAttachedProperty = property.Contains(".");
			if (isAttachedProperty)
			{
				var separatorIndex = property.IndexOf('.');

				var target = property.Remove(separatorIndex);
				property = property.Substring(separatorIndex + 1);
				var foundFullTargetType = FindType(target)?.GetFullyQualifiedTypeIncludingGlobal();

				return $"{foundFullTargetType}.{property}Property";
			}

			var currentStyleTargetType = CurrentStyleTargetType;
			if (currentStyleTargetType is null)
			{
				throw new XamlGenerationException($"Cannot convert '{property}' to DependencyProperty", location);
			}

			if (IsDependencyProperty(currentStyleTargetType, property))
			{
				return $"{currentStyleTargetType.GetFullyQualifiedTypeIncludingGlobal()}.{property}Property";
			}

			throw new XamlGenerationException($"'{property}' is not a DependencyProperty in type '{currentStyleTargetType.GetFullyQualifiedTypeExcludingGlobal()}'", location);
		}

		private string BuildRoutedEvent(string routedEventValue, IXamlLocation location)
		{
			// Parse RoutedEvent values in the format "TypeName.EventName" (e.g., "FrameworkElement.Loaded")
			// The actual validation of which events are supported is done by the property setter (e.g., EventTrigger.RoutedEvent)
			var normalizedValue = routedEventValue?.Trim();
			if (string.IsNullOrEmpty(normalizedValue))
			{
				throw new XamlGenerationException("RoutedEvent value cannot be empty.", location);
			}

			var dotIndex = normalizedValue!.LastIndexOf('.');
			if (dotIndex <= 0 || dotIndex >= normalizedValue.Length - 1)
			{
				throw new XamlGenerationException(
					$"Invalid RoutedEvent format '{routedEventValue}'. Expected format is 'TypeName.EventName' (e.g., 'FrameworkElement.Loaded').",
					location);
			}

			var typeName = normalizedValue.Substring(0, dotIndex);
			var eventName = normalizedValue.Substring(dotIndex + 1);

			// Find the type
			var type = FindType(typeName);
			if (type == null)
			{
				throw new XamlGenerationException(
					$"Could not find type '{typeName}' for RoutedEvent '{routedEventValue}'.",
					location);
			}

			// Look for a static RoutedEvent property/field named "{eventName}Event"
			var routedEventPropertyName = eventName + "Event";
			var routedEventSymbol = type.GetMembers(routedEventPropertyName)
				.FirstOrDefault(m => m.IsStatic && (m is IPropertySymbol || m is IFieldSymbol));

			if (routedEventSymbol != null && routedEventSymbol.DeclaredAccessibility == Accessibility.Public)
			{
				return $"{type.GetFullyQualifiedTypeIncludingGlobal()}.{routedEventPropertyName}";
			}

			// Fallback: the member is not found or not publicly accessible.
			// Validate that this is the Loaded event on a FrameworkElement-derived type,
			// which is the only event EventTrigger supports. In WinUI the RoutedEvent
			// property is essentially a string placeholder; the actual firing logic is
			// hard-coded to the Loaded event. We create a new RoutedEvent instance
			// via the public constructor so the generated code compiles without
			// referencing internal members.
			if (eventName == "Loaded" && IsType(type, Generation.FrameworkElementSymbol.Value))
			{
				return $"new global::Microsoft.UI.Xaml.RoutedEvent(\"{eventName}\")";
			}

			throw new XamlGenerationException(
				$"Could not find a publicly accessible RoutedEvent '{routedEventPropertyName}' on type '{type.GetFullyQualifiedTypeExcludingGlobal()}'.",
				location);
		}

		private string BuildBrush(string memberValue)
		{
			var colors = (INamedTypeSymbol)_metadataHelper.GetTypeByFullName(XamlConstants.Types.Colors);

			// This ensures that a memberValue "DarkGoldenRod" gets converted to colorName "DarkGoldenrod" (notice the lowercase 'r')
			var colorName = colors.GetProperties().FirstOrDefault(m => m.Name.Equals(memberValue, StringComparison.OrdinalIgnoreCase))?.Name;
			if (colorName != null)
			{
				return $"new global::{XamlConstants.Types.SolidColorBrush}(global::{XamlConstants.Types.Colors}.{colorName})";
			}
			else
			{
				memberValue = ColorCodeParser.ParseColorCode(memberValue);
				return $"new global::{XamlConstants.Types.SolidColorBrush}(global::{XamlConstants.Types.Color}.FromArgb({{0}}))".InvariantCultureFormat(memberValue);
			}
		}

		private string BuildThickness(string memberValue, XamlMemberDefinition owner)
		{
			// This is until we find an appropriate way to convert strings to Thickness.
			if (!memberValue.Contains(","))
			{
				memberValue = ReplaceWhitespaceByCommas(memberValue);
			}

			// Validate that all components are valid numeric values
			var components = memberValue.Split(',');
			foreach (var component in components)
			{
				var trimmed = component.Trim();
				if (!double.TryParse(trimmed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
				{
					AddError($"Invalid Thickness value '{memberValue}'. Each component must be a valid number", owner);
					return "new global::Microsoft.UI.Xaml.Thickness(0)";
				}
			}

			if (memberValue.Contains("."))
			{
				// Append 'f' to every decimal value in the thickness
				memberValue = AppendFloatSuffix(memberValue);
			}

			return "new global::Microsoft.UI.Xaml.Thickness(" + memberValue + ")";
		}

		private string BuildCornerRadius(string memberValue, XamlMemberDefinition owner)
		{
			// values can be separated by commas or whitespace
			// ensure commas are used for the constructor
			if (!memberValue.Contains(","))
			{
				memberValue = ReplaceWhitespaceByCommas(memberValue);
			}

			// Validate that all components are valid numeric values
			var components = memberValue.Split(',');
			foreach (var component in components)
			{
				var trimmed = component.Trim();
				if (!double.TryParse(trimmed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
				{
					AddError($"Invalid CornerRadius value '{memberValue}'. Each component must be a valid number", owner);
					return $"new {XamlConstants.Types.CornerRadius}(0)";
				}
			}

			return $"new {XamlConstants.Types.CornerRadius}({memberValue})";
		}

		private static string ReplaceWhitespaceByCommas(string memberValue)
		{
			// empty delimiter array = whitespace in string.Split
			return string.Join(",", memberValue.Split(Array.Empty<char>(), StringSplitOptions.RemoveEmptyEntries));
		}

		private static string AppendFloatSuffix(string memberValue)
		{
			return memberValue.Split(',')
					.Select(s => s.Contains(".") ? s + "f" : s)
					.Aggregate((s1, s2) => "{0},{1}".InvariantCultureFormat(s1, s2));
		}

		private string BuildColor(string memberValue)
		{
			var colorsSymbol = Generation.ColorsSymbol.Value;

			if (colorsSymbol.GetProperties().FirstOrDefault(p =>
				SymbolEqualityComparer.Default.Equals(p.Type, Generation.ColorSymbol.Value) &&
					p.Name.Equals(memberValue, StringComparison.OrdinalIgnoreCase)) is IPropertySymbol property)
			{
				return $"{GlobalPrefix}{XamlConstants.Types.Colors}.{property.Name}";
			}
			else
			{
				memberValue = ColorCodeParser.ParseColorCode(memberValue);

				return $"{GlobalPrefix}{XamlConstants.Types.ColorHelper}.FromARGB({memberValue})";
			}
		}

		private string BuildBindingOption(XamlMemberDefinition m, INamedTypeSymbol? propertyType, bool isTemplateBindingAttachedProperty)
		{
			// The default member is Path
			var isPositionalParameter = m.Member.Name == XamlConstants.PositionalParameters;
			var memberName = isPositionalParameter ? "Path" : m.Member.Name;

			if (m.Objects.Count > 0)
			{
				var bindingType = m.Objects.First();

				if (
					bindingType.Type.Name == "StaticResource"
					|| bindingType.Type.Name == "ThemeResource"
					)
				{
					var resourceName = bindingType.Members.First().Value?.ToString();
					return GetSimpleStaticResourceRetrieval(propertyType, resourceName);
				}

				if (bindingType.Type.Name == "RelativeSource")
				{
					var firstMember = bindingType.Members.FirstOrDefault();
					if (firstMember is null)
					{
						AddError("'Mode' is not defined on 'RelativeSource'", m);
						return "new RelativeSource(default)";
					}
					if (firstMember is not { Member.Name: XamlConstants.PositionalParameters or "Mode" })
					{
						AddError($"Property '{firstMember.Member.Name}' is not supported on 'RelativeSource'", firstMember);
						return "new RelativeSource(default)";
					}

					var resourceName = firstMember.Value?.ToString() ?? firstMember.Objects.SingleOrDefault()?.Members?.SingleOrDefault()?.Value?.ToString();
					if (resourceName is not ("None" or "TemplatedParent" or "Self"))
					{
						AddError($"'{resourceName}' is not a valid 'RelativeSourceMode'", firstMember);
						return "new RelativeSource(default)";
					}

					return $"new RelativeSource(RelativeSourceMode.{resourceName})";
				}

				if (bindingType.Type.Name == "NullExtension")
				{
					return "null";
				}

				if (IsCustomMarkupExtensionType(bindingType.Type))
				{
					return GetCustomMarkupExtensionValue(m);
				}

				if (memberName == "Converter" &&
					m.Objects.SingleOrDefault() is XamlObjectDefinition { } converterObjectDefinition)
				{
					var fullTypeName = converterObjectDefinition.Type.Name;
					var knownType = FindType(converterObjectDefinition.Type);
					if (knownType == null && converterObjectDefinition.Type.PreferredXamlNamespace.StartsWith("using:", StringComparison.Ordinal))
					{
						fullTypeName = converterObjectDefinition.Type.PreferredXamlNamespace.TrimStart("using:") + "." + converterObjectDefinition.Type.Name;
					}
					if (knownType != null)
					{
						// Override the using with the type that was found in the list of loaded assemblies
						fullTypeName = knownType.GetFullyQualifiedTypeExcludingGlobal();
					}

					return $"new {GetGlobalizedTypeName(fullTypeName)}()";
				}

				if (FindType(bindingType.Type) is INamedTypeSymbol namedTypeSymbol &&
					m.Objects.SingleOrDefault()?.Members?.SingleOrDefault() is XamlMemberDefinition { } innerMember)
				{
					m = innerMember;
				}
				else
				{
					// If type specified in the binding was not found, log and return an error message
					AddError(
						string.IsNullOrEmpty(bindingType.Type.Name)
							? "Invalid binding"
							: $"Binding type '{bindingType.Type.Name}' could not be found",
						m);

					return "null!";
				}
			}

			if (memberName == "Path")
			{
				var value = BuildLiteralValue(m, GetPropertyTypeByOwnerSymbol(Generation.DataBindingSymbol.Value, memberName, m.LineNumber, m.LinePosition), isTemplateBindingAttachedProperty: isTemplateBindingAttachedProperty);
				value = RewriteAttachedPropertyPath(value);
				return value;
			}
			else if (memberName == "ElementName")
			{
				if (m.Value == null)
				{
					throw new XamlGenerationException("The property ElementName cannot be empty", m);
				}

				// Skip the literal value, use the elementNameSubject instead
				var elementName = m.Value.ToString() ?? "";
				var value = "_" + elementName + "Subject";

				// Track referenced ElementNames
				CurrentScope.ReferencedElementNames.Add(elementName);

				return value;
			}
			else
			{
				var shouldMatchPropertyType =
					// FallbackValue can match the type of the property being bound.
					memberName == "FallbackValue" ||
					// TargetNullValue possibly doesn't match the type of the property being bound, if there is a converter
					(memberName == "TargetNullValue" &&
						m.Owner != null &&
						m.Owner.Members.None(otherMember => otherMember.Member.Name == "Converter"));
				propertyType = shouldMatchPropertyType
					? propertyType
					: GetPropertyTypeByOwnerSymbol(Generation.DataBindingSymbol.Value, memberName, m.LineNumber, m.LinePosition);
				var targetValueType = propertyType;

				// If value is typed and the property is not, the value type should be preserved.
				var explicitCast = string.Empty;
				if (propertyType?.SpecialType == SpecialType.System_Object &&
					!isPositionalParameter &&
					FindType(m.Owner?.Type) is { } actualValueType &&
					// In attribute syntax the owner is the Binding (or TemplateBinding) itself, not a typed value.
					!IsType(actualValueType, Generation.DataBindingSymbol.Value))
				{
					targetValueType = actualValueType;

					// These members of Binding will upcast enum to its underlying type.
					if (actualValueType.TypeKind == TypeKind.Enum && (
						memberName == "ConverterParameter" ||
						memberName == "FallbackValue" ||
						memberName == "TargetNullValue"
					))
					{
						explicitCast = actualValueType.EnumUnderlyingType!.SpecialType switch
						{
							// CS1008 Type byte, sbyte, short, ushort, int, uint, long, or ulong expected
							SpecialType.System_Byte => "(byte)",
							SpecialType.System_SByte => "(sbyte)",
							SpecialType.System_Int16 => "(short)",
							SpecialType.System_UInt16 => "(ushort)",
							SpecialType.System_Int32 => "(int)",
							SpecialType.System_UInt32 => "(uint)",
							SpecialType.System_Int64 => "(long)",
							SpecialType.System_UInt64 => "(ulong)",

							_ => throw new XamlGenerationException($"The enum underlying type '{actualValueType.EnumUnderlyingType}' is not expected", m),
						};
					}
				}

				var value = BuildLiteralValue(m, targetValueType);
				value = explicitCast + value;

				return value;
			}
		}

		/// <summary>
		/// WinUI also accepts an attached property in a setter target without parentheses
		/// (e.g. <c>ContentRoot.Grid.Column</c>), which the property path syntax would read as a sub-property.
		/// </summary>
		private string ParenthesizeBareAttachedProperty(string propertyName)
		{
			if (propertyName.IndexOf('(') >= 0)
			{
				return propertyName;
			}

			var parts = propertyName.Split(_dotArray);

			return parts.Length == 2 && FindType(parts[0]) is { } ownerType && IsAttachedProperty(ownerType, parts[1])
				? "(" + propertyName + ")"
				: propertyName;
		}

		private string RewriteAttachedPropertyPath(string value)
		{
			if (value.Contains("("))
			{
				foreach (var ns in _fileDefinition.Namespaces)
				{
					if (ns != null)
					{
						var clrNamespace = ns.Namespace.TrimStart("using:");

						value = value.Replace("(" + ns.Prefix + ":", "(" + clrNamespace + ":");
					}
				}

				var match = Regex.Match(value, @"(\(.*?\))");

				if (match.Success)
				{
					do
					{
						if (!match.Value.Contains(":"))
						{
							// if there is no ":" this means that the type is using the default
							// namespace, so try to resolve the best way we can.

							var parts = match.Value.Trim(_parenthesesArray).Split(_dotArray);

							if (parts.Length == 2)
							{
								var targetType = FindType(parts[0]);

								if (targetType != null)
								{
									var newPath = targetType.ContainingNamespace.ToDisplayString() + ":" + targetType.Name + "." + parts[1];

									value = value.Replace(match.Value, '(' + newPath + ')');
								}
							}
						}
					}
					while ((match = match.NextMatch()).Success);
				}
			}

			return value;
		}

		private void BuildLiteralProperties(IIndentedStringBuilder writer, XamlObjectDefinition objectDefinition, string? closureName = null)
		{
			var extendedProperties = GetExtendedProperties(objectDefinition);

			bool PropertyFilter(XamlMemberDefinition member)
			{
				var type = FindType(member.Member.DeclaringType);
				return IsType(objectDefinition.Type, type)
					&& !IsAttachedProperty(type, member.Member.Name)
					&& !IsLazyVisualStateManagerProperty(member)
					&& _metadataHelper.FindEventType(type, member.Member.Name) == null
					&& !IsXNameMember(member, objectDefinition.Type)
					&& member.Member.Name != "_UnknownContent"; // We are defining the elements of a collection explicitly declared in XAML
			}

			BuildLiteralPropertiesWithFilter(writer, objectDefinition, closureName, extendedProperties, PropertyFilter);
		}

		private void BuildLiteralLazyVisualStateManagerProperties(IIndentedStringBuilder writer, XamlObjectDefinition objectDefinition, string? closureName = null)
		{
			var extendedProperties = GetExtendedProperties(objectDefinition);

			bool PropertyFilter(XamlMemberDefinition member)
				=> IsLazyVisualStateManagerProperty(member);

			BuildLiteralPropertiesWithFilter(writer, objectDefinition, closureName, extendedProperties, PropertyFilter);
		}

		private void BuildLiteralPropertiesWithFilter(
			IIndentedStringBuilder writer,
			XamlObjectDefinition objectDefinition,
			string? closureName,
			IEnumerable<XamlMemberDefinition> extendedProperties,
			Func<XamlMemberDefinition, bool> propertyPredicate
		)
		{
			if (extendedProperties.Any())
			{
				TryAnnotateWithGeneratorSource(writer);

				var objectUid = GetObjectUid(objectDefinition);
				var closingPunctuation = string.IsNullOrWhiteSpace(closureName) ? "," : ";";

				foreach (var member in extendedProperties)
				{
					var fullValueSetter = string.IsNullOrWhiteSpace(closureName) ? member.Member!.Name : "{0}.{1}".InvariantCultureFormat(closureName, member.Member!.Name);

					// Exclude attached properties, must be set in the extended apply section.
					// If there is no type attached, this can be a binding.
					// Exclude lazy initialized properties, those are always in the extended block.
					if (propertyPredicate(member))
					{
						if (member.Objects.None())
						{
							if (IsInitializableCollection(member.Member))
							{
								// WinUI Grid succinct syntax
								if (member.Owner?.Type.Name == "Grid" &&
									member.Owner?.Type.PreferredXamlNamespace == XamlConstants.PresentationXamlXmlNamespace &&
									(member.Member.Name == "ColumnDefinitions" || member.Member.Name == "RowDefinitions") &&
									member.Member.PreferredXamlNamespace == XamlConstants.PresentationXamlXmlNamespace &&
									member.Value is string definitions)
								{
									using (writer.BlockInvariant($"{fullValueSetter} = "))
									{
										var propertyName = member.Member.Name == "ColumnDefinitions"
											? "Width"
											: "Height";

										var values = definitions
											.Split(',')
											.Select(static definition => definition.Trim())
											.ToArray();

										foreach (var value in values)
										{
											using (writer.BlockInvariant($"new global::{(member.Member.Name == "ColumnDefinitions" ? XamlConstants.Types.ColumnDefinition : XamlConstants.Types.RowDefinition)}"))
											{
												writer.AppendLineInvariantIndented("{0} = {1}", propertyName, BuildGridLength(value));
											}

											writer.AppendLineIndented(",");
										}
									}
									writer.AppendLineIndented(",");
								}
								else
								{
									writer.AppendLineIndented("// Empty collection");
								}
							}
							else
							{
								INamedTypeSymbol? setterPropertyType = null;
								if (member.Owner?.Type.Name == "Setter" &&
									member.Member.Name == "Value")
								{
									if (FindMember(member.Owner, "Property") is { Value: string setterPropertyName })
									{
										setterPropertyType = GetDependencyPropertyTypeForSetter(setterPropertyName);
									}
									else if (CurrentStyleTargetType is not null && GetMember(member.Owner, "Target") is { Value: string setterTarget })
									{
										// TODO: Confirm if (or not) we need to find the type even if we are not in a Style.
										setterPropertyType = GetDependencyPropertyTypeForSetter(setterTarget);
									}
								}
								else if (member.Owner?.Type.Name == "Setter" && member.Member.Name == "Target" && CurrentStyleTargetType is not null)
								{
									// A setter's Target inside a style will set Property instead of Target
									fullValueSetter = string.IsNullOrWhiteSpace(closureName) ? "Property" : $"{closureName}.Property";
								}

								if (FindPropertyType(member.Member) != null)
								{
									writer.AppendLineInvariantIndented("{0} = {1}{2}", fullValueSetter, BuildLiteralValue(member, propertyType: setterPropertyType, objectUid: objectUid ?? ""), closingPunctuation);
								}
								else
								{
									if (IsRelevantNamespace(member?.Member?.PreferredXamlNamespace)
										&& IsRelevantProperty(member?.Member))
									{
										GenerateError(
											writer,
											$"Property '{member?.Member?.Name}' does not exist on '{member?.Member?.DeclaringType?.Name}'",
											member);
									}
									else
									{
										GenerateSilentWarning(
											writer,
											$"Property '{member?.Member?.Name}' does not exist on '{member?.Member?.DeclaringType?.Name}', this error was however considered irrelevant by the XamlFileGenerator",
											member);
									}
								}
							}
						}
						else
						{
							var nonBindingObjects = member
								.Objects
								.Where(m =>
									m.Type.Name != "Binding"
									&& m.Type.Name != "Bind"
									&& m.Type.Name != "StaticResource"
									&& m.Type.Name != "ThemeResource"
									&& m.Type.Name != "CustomResource"
									&& m.Type.Name != "TemplateBinding"
									&& !IsCustomMarkupExtensionType(m.Type)
								);

							if (nonBindingObjects.Any())
							{
								var isInitializableCollection = IsInitializableCollection(member.Member);
								var isInlineCollection = IsInlineCollection(member.Member, nonBindingObjects);

								if (isInlineCollection && closureName != null)
								{
									foreach (var child in nonBindingObjects)
									{
										writer.AppendLineIndented($"{fullValueSetter}.Add(");
										using (writer.Indent())
										{
											BuildChild(writer, member, child);
										}
										writer.AppendLineIndented(");");
									}
								}
								else if (isInitializableCollection || isInlineCollection)
								{
									using (writer.BlockInvariant($"{fullValueSetter} = "))
									{
										foreach (var child in nonBindingObjects)
										{
											BuildChild(writer, member, child);
											writer.AppendLineIndented(",");
										}
									}
								}
								else
								{
									writer.AppendIndented($"{fullValueSetter} = ");
									var nonBindingObject = nonBindingObjects.First();
									BuildChild(writer, member, nonBindingObject);
								}

								writer.AppendLineIndented(closingPunctuation);
							}
						}
					}
					else if (member.Member.DeclaringType == null && member.Member.Name == "Name")
					{
						// This is a special case, where the declaring type is from the x: namespace,
						// but is considered of an unknown type. This can happen when providing the
						// name of a control using x:Name instead of Name.
						var hasNameProperty = HasProperty(objectDefinition.Type, "Name");
						if (hasNameProperty && !IsXNameProvider(objectDefinition.Type))
						{
							writer.AppendLineInvariantIndented("{0} = \"{1}\"{2}", fullValueSetter, member.Value, closingPunctuation);
						}
					}
				}
			}
		}

		// WinUI sets x:Name on types like VisualState whose Name is get-only.
		private static void BuildSetXName(XamlLazyApplyBlockIIndentedStringBuilder writer, string? name)
			=> writer.AppendLineIndented($"{GlobalPrefix}Uno.UI.Helpers.MarkupHelper.SetXName({writer.AppliedParameterName}, \"{name}\");");

		private bool IsLazyVisualStateManagerProperty(XamlMemberDefinition member)
			=> member.Owner != null
				&& member.Owner.Type.Name switch
				{
					"VisualState" => (member.Member.Name == "Storyboard"
									|| member.Member.Name == "Setters") && !HasDescendantsWithXName(member),
					"VisualTransition" => member.Member.Name == "Storyboard" && !HasDescendantsWithXName(member),
					_ => false,
				};

		private bool IsLazyVisualStateManagerProperty(IPropertySymbol property)
			=> property.ContainingSymbol.Name switch
			{
				"VisualState" => property.Name == "Storyboard"
								|| property.Name == "Setters",
				"VisualTransition" => property.Name == "Storyboard",
				_ => false,
			};

		/// <summary>
		/// Determines if the member is inline initializable and the first item is not a new collection instance
		/// </summary>
		private bool IsInlineCollection(XamlMember member, IEnumerable<XamlObjectDefinition> elements)
		{
			var declaringType = member.DeclaringType;
			var propertyName = member.Name;
			var property = GetPropertyWithName(declaringType, propertyName);

			if (property?.Type is INamedTypeSymbol collectionType)
			{
				if (IsCollectionOrListType(collectionType) && elements.FirstOrDefault() is XamlObjectDefinition first)
				{
					var firstElementType = GetType(first.Type);

					return !SymbolEqualityComparer.Default.Equals(collectionType, firstElementType);
				}
			}

			return false;
		}

		private static bool IsLocalizedString(INamedTypeSymbol? propertyType, string? objectUid)
		{
			return !objectUid.IsNullOrEmpty() && IsLocalizablePropertyType(propertyType);
		}

		internal static bool IsLocalizablePropertyType(INamedTypeSymbol? propertyType)
		{
			return propertyType is { SpecialType: SpecialType.System_String or SpecialType.System_Object };
		}

		private string? GetObjectUid(XamlObjectDefinition objectDefinition)
		{
			string? objectUid = null;
			var localizedObject = FindMember(objectDefinition, "Uid");
			if (localizedObject?.Value != null)
			{
				objectUid = localizedObject.Value.ToString();
			}

			return objectUid;
		}

		/// <summary>
		/// Gets a basic class that implements a know collection or list interface
		/// </summary>
		private bool GetKnownNewableListOrCollectionInterface(INamedTypeSymbol? type, [NotNullWhen(true)] out string? newableTypeName)
		{
			switch (type?.Name)
			{
				case "ICollection":
				case "IList":
					newableTypeName = type.IsGenericType ?
						"List<{0}>".InvariantCultureFormat(GetFullGenericTypeName(type.TypeArguments.Single() as INamedTypeSymbol)) :
						"List<System.Object>";
					return true;
			}

			newableTypeName = null;
			return false;
		}

		private IEnumerable<XamlMemberDefinition> GetExtendedProperties(XamlObjectDefinition objectDefinition)
		{
			var objectUid = GetObjectUid(objectDefinition);
			var hasUnkownContentOnly = objectDefinition.Members.All(m => m.Member.Name == "_UnknownContent");

			return objectDefinition
				.Members
				.Where(m =>
					(
						m.Member.Name != "_UnknownContent"

						&& m.Member.Name != "Resources"
						&& !(m.Member.Name == "Key" && m.Member.PreferredXamlNamespace == XamlConstants.XamlXmlNamespace)
					)
					||
					(
						m.Member.Name == "Content" && HasMarkupExtension(m)
					)
					||
					(
						m.Member.Name == "Content" && IsLocalizedString(FindPropertyType(m.Member), objectUid)
					)
					||
					(
						m.Member.Name == "Style" && HasBindingMarkupExtension(m)
					)
					|| IsAttachedProperty(m)
					|| IsLazyVisualStateManagerProperty(m)
					||
					(
						// If the object is a collection and it has both _UnknownContent (i.e. an item) and other properties defined,
						// we cannot use property ADN collection initializer syntax at same time, so we will add items using an ApplyBlock.
						m.Member.Name == "_UnknownContent" && !hasUnkownContentOnly && FindType(m.Owner?.Type) is INamedTypeSymbol type && IsCollectionOrListType(type)
					)
				);
		}

		private static bool IsNewScope(XamlObjectDefinition xamlObjectDefinition)
		{
			return xamlObjectDefinition.Type.Name
				is "DataTemplate"
				or "ItemsPanelTemplate"
				or "ControlTemplate";
		}

		private void BuildChild(IIndentedStringBuilder writer, XamlMemberDefinition? owner, XamlObjectDefinition xamlObjectDefinition, string? outerClosure = null)
		{
			_generatorContext.CancellationToken.ThrowIfCancellationRequested();

			using var scopeAutoDisposable = LogicalScope(xamlObjectDefinition);

			TryAnnotateWithGeneratorSource(writer);
			var typeName = xamlObjectDefinition.Type.Name;
			var fullTypeName = xamlObjectDefinition.Type.Name;

			var knownType = FindType(xamlObjectDefinition.Type);

			if (knownType == null && xamlObjectDefinition.Type.PreferredXamlNamespace.StartsWith("using:", StringComparison.Ordinal))
			{
				fullTypeName = xamlObjectDefinition.Type.PreferredXamlNamespace.TrimStart("using:") + "." + xamlObjectDefinition.Type.Name;
			}

			if (knownType != null)
			{
				// Override the using with the type that was found in the list of loaded assemblies
				fullTypeName = knownType.GetFullyQualifiedTypeExcludingGlobal();
			}

			IDisposable? endPreservePropertiesIndent = null;
			if (typeName != "NullExtension")
			{
				writer.AppendLineIndented($"{(NeedsPreserveProperties(knownType) ? _preserveProperties : "")}(");
				endPreservePropertiesIndent = writer.Indent();
			}
			using var endPreserveProperties = (typeName == "NullExtension") ? null : new DisposableAction(() =>
			{
				endPreservePropertiesIndent?.Dispose();
				writer.AppendLineIndented(")");
			});

			using (TrySetDefaultBindMode(xamlObjectDefinition))
			{
				try
				{
					if (IsNewScope(xamlObjectDefinition)) // a.k.a. IsTemplate()
					{
						// The unknown content is what's inside the DataTemplate element, but for the location we want the position of the "DataTemplate" element.
						var contentDefinition = xamlObjectDefinition.Members.FirstOrDefault(m => m.Member.Name == XamlConstants.UnknownContent);
						var contentLocation = (IXamlLocation)xamlObjectDefinition.Members.FirstOrDefault(m => m.Member.Name == "Key") ?? xamlObjectDefinition;

						var contentType = "_View";

						if (_isHotReloadEnabled)
						{
							// If hot reload is enabled, we want to pre-generate a sub-type and a factory method even if the template is empty,
							// so variation of code is smaller compared to not provide any method to the ctor of the template.
							// For this we inject a fake _UnknownMember with a single `null` content object.
							contentDefinition ??= new XamlMemberDefinition(
								new XamlMember(
									XamlConstants.UnknownContent,
									new XamlType(XamlConstants.BaseXamlNamespace, "UIElement", new List<XamlType>(), new XamlSchemaContext()),
									false),
								xamlObjectDefinition.LineNumber,
								xamlObjectDefinition.LinePosition,
								xamlObjectDefinition)
							{
								Objects =
							{
								new XamlObjectDefinition(
									new XamlType(XamlConstants.BaseXamlNamespace, "NullExtension", [], new()),
									xamlObjectDefinition)
							}
							};
						}

						string GetCacheBrokerForHotReload()
							=> _isHotReloadEnabled
								? $"\"{_fileDefinition.Checksum}\".ToString(); // Forces this method to be updated (and use updated sub class type) when the file is being updated through Hot Reload"
								: string.Empty;

						if (contentDefinition is null)
						{
							// Note: When HR enabled, we still generate a factory method so we will be able to add content later in it.
							writer.AppendIndented($"new {GetGlobalizedTypeName(fullTypeName)}(/* This template does not have a content for this platform */)");
						}
						else
						{
							// To prevent conflicting names whenever we are working with dictionaries, subClass index is a Guid in those cases
							var isTopLevel = _scopeStack.Count == 1 && _scopeStack.Last().Name.EndsWith("RD", StringComparison.Ordinal);
							var namespacePrefix = isTopLevel ? "__Resources." : "";
							var subclassName = RegisterChildSubclass(contentDefinition.Key, contentDefinition, contentType);
							// Note: Even if possible, do not create a `static` method that could be confused with instance methods when using HR.
							//		 This would drive to 'ENC0004: Updating the modifiers of method requires restarting the application.'
							var modifier = _isHotReloadEnabled ? string.Empty : "static ";
							var buildMethod = CurrentScope.RegisterMethod(
								$"Build_{subclassName.TrimStart('_')}",
								(name, sb) => TryAnnotateWithGeneratorSource(sb).AppendMultiLineIndented($$"""
								private {{modifier}}{{contentType}} {{name}}(object __owner, global::Uno.UI.TemplateMaterializationSettings __settings)
								{
									{{GetCacheBrokerForHotReload()}}
									return new {{namespacePrefix}}{{CurrentScope.SubClassesRoot}}.{{subclassName}}().Build(__owner, __settings);
								}
								"""));

							// The builder ctors are internal, so generated code (which lives in the app assembly)
							// goes through MarkupHelper. Unknown template types keep the ctor form.
							var templateFactory = xamlObjectDefinition.Type.Name switch
							{
								"DataTemplate" or "ControlTemplate" or "ItemsPanelTemplate"
									=> $"global::Uno.UI.Helpers.MarkupHelper.Create{xamlObjectDefinition.Type.Name}",
								_ => $"new {GetGlobalizedTypeName(fullTypeName)}",
							};

							writer.AppendIndented($"{templateFactory}({CurrentResourceOwnerName}, {buildMethod})");
						}

						writer.AppendLine();

						if (_isHotReloadEnabled)
						{
							// Sets the location for the <Data|Control|...>Template
							using var applyWriter = CreateApplyBlock(writer, xamlObjectDefinition);
							TrySetOriginalSourceLocation(applyWriter, applyWriter.AppliedParameterName, contentLocation);
						}
					}
					else if (typeName == "NullExtension")
					{
						writer.AppendIndented("null");
					}
					else if (
						typeName == "StaticResource"
						|| typeName == "ThemeResource"
						|| typeName == "Binding"
						|| typeName == "Bind"
						|| typeName == "TemplateBinding"
						)
					{
						if (owner == null)
						{
							// 500 - Internal XAML Code gen error
							throw new XamlGenerationException($"An owner is required for '{typeName}'", xamlObjectDefinition);
						}

						BuildComplexPropertyValue(writer, owner, null, closureName: outerClosure, generateAssignation: outerClosure != null);
					}
					else if (HasInitializer(xamlObjectDefinition))
					{
						BuildInitializer(writer, xamlObjectDefinition, owner);
						Safely(() => BuildLiteralProperties(writer, xamlObjectDefinition));
					}
					else if (fullTypeName == XamlConstants.Types.ResourceDictionary)
					{
						InitializeAndBuildResourceDictionary(writer, xamlObjectDefinition, setIsParsing: true);
						Safely(() => BuildExtendedProperties(writer, xamlObjectDefinition));
					}
					else
					{
						var hasCustomInitalizer = HasCustomInitializer(knownType);

						if (hasCustomInitalizer)
						{
							var implicitContent = FindImplicitContentMember(xamlObjectDefinition);
							if (implicitContent == null)
							{
								throw new XamlGenerationException($"Unable to find content value on '{xamlObjectDefinition}'", xamlObjectDefinition);
							}

							writer.AppendIndented(BuildLiteralValue(implicitContent, knownType, owner));
						}
						else if (TryBuildVisualStateSetter(writer, xamlObjectDefinition)
							|| TryBuildObjectAnimation(writer, xamlObjectDefinition))
						{
						}
						else
						{
							var isStyle = fullTypeName == XamlConstants.Types.Style;
							if (isStyle)
							{
								var targetTypeNode = GetMember(xamlObjectDefinition, "TargetType");
								if (targetTypeNode.Value == null)
								{
									throw new XamlGenerationException("TargetType cannot be empty", xamlObjectDefinition);
								}

								var targetType = targetTypeNode.Value.ToString();
								_currentStyleTargetTypeStack.Push(FindType(targetType));
							}

							using (TryGenerateDeferedLoadStrategy(writer, knownType, xamlObjectDefinition))
							{
								using (writer.BlockInvariant("new {0}{1}", GetGlobalizedTypeName(fullTypeName), GenerateConstructorParameters(knownType)))
								{
									TrySetParsing(writer, knownType, isInitializer: true);
									RegisterAndBuildResources(writer, xamlObjectDefinition, isInInitializer: true);
									Safely(() => BuildLiteralProperties(writer, xamlObjectDefinition));
									Safely(() => BuildProperties(writer, xamlObjectDefinition));
									Safely(() => BuildInlineLocalizedProperties(writer, xamlObjectDefinition, knownType));
								}

								if (fullTypeName == XamlConstants.Types.Setter && FindMember(xamlObjectDefinition, "Value") is { } valueNode &&
										valueNode.Objects.Count == 1)
								{
									var setterValueObject = valueNode.Objects[0];
									if (setterValueObject.Type.Name == "Bind")
									{
										writer.AppendLineIndented(".MakeSetterMutable()");
									}

									var isThemeResource = setterValueObject.Type.Name == "ThemeResource";
									var isStaticResourceForHotReload = _isHotReloadEnabled && setterValueObject.Type.Name == "StaticResource";
									if (isThemeResource || isStaticResourceForHotReload)
									{
										writer.AppendLineInvariantIndented(".ApplyThemeResourceUpdateValues(\"{0}\", {1}, {2}, {3})", setterValueObject.Members.FirstOrDefault()?.Value, ParseContextPropertyAccess, isThemeResource ? "true" : "false", _isHotReloadEnabled ? "true" : "false");
									}
								}

								if (isStyle)
								{
									if (_isHotReloadEnabled)
									{
										using (var applyWriter = CreateApplyBlock(writer, xamlObjectDefinition, Generation.StyleSymbol.Value)) // TODO: Validate if the FindType(xamlObjectDefinition) resolves properly and remove the redundant parameter Generation.StyleSymbol.Value
										{
											TrySetOriginalSourceLocation(applyWriter, applyWriter.AppliedParameterName, xamlObjectDefinition);
										}
									}
								}

								Safely(() => BuildExtendedProperties(writer, xamlObjectDefinition));
							}

							if (isStyle)
							{
								_currentStyleTargetTypeStack.Pop();
							}
						}
					}
				}
				catch (XamlGenerationException xamlGenError)
				{
					_errors.Add(xamlGenError);
					writer.AppendLineIndented($"default! /* {xamlGenError.Message} (line: {xamlGenError.LineNumber} | pos: {xamlGenError.LinePosition}) */");
				}
			}
		}

		/// <summary>
		/// Whether the creation of an object has to tell the trimmer to keep the properties of its type. The methods of a
		/// class declared for a template are kept or removed together, so there it is told once per type.
		/// </summary>
		private bool NeedsPreserveProperties(INamedTypeSymbol? type)
		{
			if (_isHotReloadEnabled || !CurrentScope.IsSubclass || type is null)
			{
				return true;
			}

			for (var current = type; current is not null; current = current.BaseType)
			{
				if (current.Name == "MarkupExtension")
				{
					// The object built is what the extension provides, of a type unknown here.
					return true;
				}
			}

			return CurrentScope.PreservedTypes.Add(type.GetFullyQualifiedTypeExcludingGlobal());
		}

		/// <summary>
		/// Set the 'IsParsing' flag. This should be the first property set when an element is parsed.
		/// </summary>
		private void TrySetParsing(IIndentedStringBuilder writer, INamedTypeSymbol? type, bool isInitializer)
		{
			TryAnnotateWithGeneratorSource(writer);
			if (HasIsParsing(type))
			{
				var basePrefix = !isInitializer ? "base." : string.Empty;
				var initializerSuffix = isInitializer ? "," : ";";
				writer.AppendLineIndented($"{basePrefix}IsParsing = true{initializerSuffix}");
			}
		}

		private bool HasChildrenWithPhase(XamlObjectDefinition xamlObjectDefinition)
		{
			if (xamlObjectDefinition.Owner?.Type.Name == "DataTemplate")
			{

				var q = from element in EnumerateSubElements(xamlObjectDefinition.Owner)
						let phase = FindMember(element, "Phase")?.Value
						where phase != null
						select phase;

				return q.Any();
			}

			return false;
		}

		private string? GenerateRootPhases(XamlObjectDefinition xamlObjectDefinition, string ownerVariable)
		{
			if (xamlObjectDefinition.Owner?.Type.Name == "DataTemplate")
			{
				var q = from element in EnumerateSubElements(xamlObjectDefinition.Owner)
						let phase = FindMember(element, "Phase")?.Value
						where phase != null
						select int.Parse(phase.ToString() ?? "", CultureInfo.InvariantCulture);

				var phases = q.Distinct().ToArray();

				if (phases.Length > 0)
				{
					var phasesValue = phases.OrderBy(i => i).Select(s => s.ToString(CultureInfo.InvariantCulture)).JoinBy(",");
					return $"global::Uno.UI.FrameworkElementHelper.SetDataTemplateRenderPhases({ownerVariable}, new []{{{phasesValue}}});";
				}
			}

			return null;
		}

		private XamlObjectDefinition? GetControlOwner(XamlObjectDefinition? owner)
		{
			if (owner != null)
			{
				do
				{
					var type = GetType(owner.Type);

					if (type.Is(Generation.UIElementSymbol.Value))
					{
						return owner;
					}

					owner = owner.Owner;
				}
				while (owner != null);
			}

			return null;
		}

		/// <summary>
		/// Builds the x:Name cache for faster lookups in <see cref="FindSubElementByName(XamlObjectDefinition, string)"/>.
		/// </summary>
		/// <remarks>
		/// The lookup is performed by searching for the x:Name, then determine if one of the ancestors
		/// is known. This avoids doing linear lookups at many levels recusively for the same nodes.
		/// </remarks>
		private void BuildNameCache(XamlObjectDefinition topLevelControl)
		{
			foreach (var element in EnumerateSubElements(topLevelControl))
			{
				var nameMember = FindNameMember(element);

				if (nameMember?.Value is string name)
				{
					if (!_nameCache.TryGetValue(name, out var list))
					{
						_nameCache[name] = list = new();
					}

					list.Add(element);
				}
			}
		}

		private List<string> FindNamesIn(XamlObjectDefinition xamlObjectDefinition)
		{
			var list = new List<string>();
			foreach (var element in EnumerateSubElements(xamlObjectDefinition, stoppingCondition: IsNewScope))
			{
				var nameMember = FindNameMember(element);

				if (nameMember?.Value is string name)
				{
					list.Add(name);
				}
			}

			return list;
		}

		/// <summary>
		/// Statically finds a element by name, given a xaml element root
		/// </summary>
		/// <param name="xamlObject">The root from which to start the search</param>
		/// <param name="elementName">The x:Name value to search for</param>
		/// <returns></returns>
		private XamlObjectDefinition? FindSubElementByName(XamlObjectDefinition xamlObject, string elementName)
		{
			if (_nameCache.TryGetValue(elementName, out var list))
			{
				// Found a matching x:Name in the document, now find one that
				// is a child of the xamlObject parameter.

				foreach (var namedObject in list)
				{
					var current = namedObject;

					do
					{
						if (ReferenceEquals(xamlObject, current))
						{
							return namedObject;
						}

						current = current.Owner;

					} while (current is not null);
				}
			}

			return null;
		}

		/// <summary>
		/// Statically finds a element by name, given a xaml element root
		/// </summary>
		/// <param name="xamlObject">The root from which to start the search</param>
		/// <param name="elementName">The x:Name value to search for</param>
		/// <returns></returns>
		private IEnumerable<XamlObjectDefinition> EnumerateSubElements(XamlObjectDefinition xamlObject, Func<XamlObjectDefinition, bool>? stoppingCondition = null)
		{
			yield return xamlObject;

			foreach (var member in xamlObject.Members)
			{
				// A markup extension's members are values handed to the extension, not members of an
				// element, so its subtree is not part of the element tree. Walking it would mistake
				// e.g. `{local:ResourceString Name=Foo}` for an element named "Foo".
				foreach (var element in EnumerateSubElements(member.Objects, stoppingCondition, skipMarkupExtensions: true))
				{
					yield return element;
				}
			}

			var objects = xamlObject.Objects;

			foreach (var element in EnumerateSubElements(objects, stoppingCondition))
			{
				yield return element;
			}
		}

		private IEnumerable<XamlObjectDefinition> EnumerateSubElements(IEnumerable<XamlObjectDefinition> objects, Func<XamlObjectDefinition, bool>? stoppingCondition, bool skipMarkupExtensions = false)
		{
			foreach (var child in objects.Safe())
			{
				if (stoppingCondition != null && stoppingCondition(child))
				{
					continue;
				}

				if (skipMarkupExtensions && IsMarkupExtensionObject(child))
				{
					continue;
				}

				yield return child;

				foreach (var innerElement in EnumerateSubElements(child, stoppingCondition))
				{
					if (stoppingCondition != null && stoppingCondition(innerElement))
					{
						continue;
					}

					yield return innerElement;
				}
			}

			yield break;
		}

		private IDisposable? TryGenerateDeferedLoadStrategy(IIndentedStringBuilder writer, INamedTypeSymbol? targetType, XamlObjectDefinition definition)
		{
			TryAnnotateWithGeneratorSource(writer);
			var strategy = FindMember(definition, "DeferLoadStrategy");
			var loadMember = FindMember(definition, "Load");
			var hasLoadMarkup = HasMarkupExtension(loadMember);

			if (strategy?.Value?.ToString()?.ToLowerInvariant() == "lazy"
				|| loadMember?.Value?.ToString()?.ToLowerInvariant() == "false"
				|| hasLoadMarkup)
			{
				var nameMember = FindNameMember(definition);
				var nameField = nameMember is { Value: string name } ? SanitizeResourceName(name) : null;

				if (loadMember != null && nameMember == null)
				{
					// XamlCompiler error WMC0907: Element must have x:Name attribute specified since it uses x:Load.
					AddError("Element must have x:Name attribute specified since it uses x:Load.", loadMember);
					return null;
				}


				if (loadMember != null && (
					definition.Owner?.Type?.Name is "DataTemplate" ||
					IsDirectChildOfResourceDictionary(definition)
				))
				{
					// XamlCompiler error WMC0913: x:Load cannot be used on the root of a Page, User Control or DataTemplate, or direct children of a Resource Dictionary,
					// and can only be used on elements of type UIElement or FlyoutBase
					AddError("x:Load cannot be used on the root of a Page, User Control or DataTemplate, or direct children of a Resource Dictionary, and can only be used on elements of type UIElement or FlyoutBase", loadMember);
					return null;
				}

				var elementStubBaseType = Generation.ElementStubSymbol.Value.BaseType;
				if (!(targetType?.Is(elementStubBaseType) ?? false))
				{
					writer.AppendLineIndented($"/* Lazy DeferLoadStrategy was ignored because the target type is not based on {elementStubBaseType?.GetFullyQualifiedTypeExcludingGlobal()} */");
					return null;
				}

				writer.AppendLineIndented($"new {XamlConstants.Types.ElementStub}(() => ");

				var disposable = new DisposableAction(() =>
				{
					writer.AppendIndented(")");
				});

				var xLoadScopeDisposable = XLoadScope();

				return new DisposableAction(() =>
				{
					disposable?.Dispose();

					using (var innerWriter = CreateApplyBlock(writer, definition, Generation.ElementStubSymbol.Value))
					{
						if (nameMember != null)
						{
							innerWriter.AppendLineIndented(
								$"{innerWriter.AppliedParameterName}.Name = \"{nameMember.Value}\";"
							);

							// Set the element name to the stub, then when the stub will be replaced
							// the actual target control will override it.
							innerWriter.AppendLineIndented(
								$"_{nameField}Subject.ElementInstance = {innerWriter.AppliedParameterName};"
							);
						}

						var members = new List<XamlMemberDefinition>();

						if (hasLoadMarkup)
						{
							members.Add(GenerateBinding("Load", loadMember, definition));
						}

						var isInsideFrameworkTemplate = IsMemberInsideFrameworkTemplate(definition).isInside;

						var needsBindingUpdates = HasXBindMarkupExtension(definition) || HasMarkupExtensionNeedingComponent(definition);
						var childrenNeedBindingUpdates = CurrentXLoadScope?.Components.Any(c => HasXBindMarkupExtension(c.ObjectDefinition) || HasMarkupExtensionNeedingComponent(c.ObjectDefinition)) ?? false;
						if ((!_isTopLevelDictionary || isInsideFrameworkTemplate) && (needsBindingUpdates || childrenNeedBindingUpdates))
						{
							var xamlObjectDef = new XamlObjectDefinition(_elementStubXamlType, definition);
							xamlObjectDef.Members.AddRange(members);

							var componentName = AddComponentForParentScope(xamlObjectDef).MemberName;
							innerWriter.AppendLineIndented($"__that.{componentName} = {innerWriter.AppliedParameterName};");

							if (!isInsideFrameworkTemplate)
							{
								EnsureXClassName();

								innerWriter.AppendLineIndented($"var {componentName}_update_That = ({CurrentResourceOwnerName} as global::Uno.UI.DataBinding.IWeakReferenceProvider).WeakReference;");

								using (innerWriter.BlockInvariant($"void {componentName}_update(global::Microsoft.UI.Xaml.ElementStub sender)"))
								{
									using (innerWriter.BlockInvariant($"if ({componentName}_update_That.Target is {_xClassName} that)"))
									{

										using (innerWriter.BlockInvariant($"if (sender.IsMaterialized)"))
										{
											innerWriter.AppendLineIndented($"that.Bindings.UpdateResources();");
											if (nameMember?.Value is string xName)
											{
												innerWriter.AppendLineIndented($"that.Bindings.NotifyXLoad(\"{xName}\");");
											}
										}

										using (innerWriter.BlockInvariant("else"))
										{
											var elementNames = FindNamesIn(definition);
											foreach (var elementName in elementNames)
											{
												innerWriter.AppendLineIndented($"that._{elementName}Subject.ElementInstance = null;");
											}

											if (CurrentXLoadScope is not null)
											{
												BuildxBindEventHandlerUnInitializers(innerWriter, CurrentXLoadScope.xBindEventsHandlers, "that.");
											}
										}
									}
								}

								innerWriter.AppendLineIndented($"{innerWriter.AppliedParameterName}.MaterializationChanged += {componentName}_update;");

								innerWriter.AppendLineIndented($"var owner = this;");

								if (_isHotReloadEnabled)
								{
									// Attach the current context to itself to avoid having a closure in the lambda
									innerWriter.AppendLineIndented($"global::Uno.UI.Helpers.MarkupHelper.SetElementProperty({innerWriter.AppliedParameterName}, \"{componentName}_owner\", owner);");
								}

								using (innerWriter.BlockInvariant($"void {componentName}_materializing(object sender)"))
								{
									if (_isHotReloadEnabled)
									{
										innerWriter.AppendLineIndented($"var owner = global::Uno.UI.Helpers.MarkupHelper.GetElementProperty<{CurrentScope.ClassName}>(sender, \"{componentName}_owner\");");
									}

									// Refresh the bindings when the ElementStub is unloaded. This assumes that
									// ElementStub will be unloaded **after** the stubbed control has been created
									// in order for the component field to be filled, and Bindings.Update() to do its work.

									using (innerWriter.BlockInvariant($"if ({componentName}_update_That.Target is {_xClassName} that)"))
									{
										if (CurrentXLoadScope != null)
										{
											foreach (var component in CurrentXLoadScope.Components)
											{
												innerWriter.AppendLineIndented($"that.{component.VariableName}.ApplyXBind();");
												innerWriter.AppendLineIndented($"that.{component.VariableName}.UpdateResourceBindings();");
											}

											BuildxBindEventHandlerInitializers(innerWriter, CurrentXLoadScope.xBindEventsHandlers, "that.");
										}
									}
								}

								innerWriter.AppendLineIndented($"{innerWriter.AppliedParameterName}.Materializing += {componentName}_materializing;");
							}
							else
							{
								// TODO for https://github.com/unoplatform/uno/issues/6700
							}
						}

						XamlMemberDefinition GenerateBinding(string name, XamlMemberDefinition? memberDefinition, XamlObjectDefinition owner)
						{
							var def = new XamlMemberDefinition(
								new XamlMember(name,
									_elementStubXamlType,
									false
								), 0, 0,
								owner
							);

							if (memberDefinition != null)
							{
								def.Objects.AddRange(memberDefinition.Objects);
							}

							BuildComplexPropertyValue(innerWriter, def, innerWriter.AppliedParameterName + ".", innerWriter.AppliedParameterName);

							return def;
						}
					}

					xLoadScopeDisposable?.Dispose();
				});
			}

			return null;
		}


		/// <summary>
		/// Set the active DefaultBindMode, if x:DefaultBindMode is defined on this <paramref name="xamlObjectDefinition"/>.
		/// </summary>
		private IDisposable? TrySetDefaultBindMode(XamlObjectDefinition xamlObjectDefinition, string? ambientDefaultBindMode = null)
		{
			var definedMode = xamlObjectDefinition
				.Members
				.FirstOrDefault(m => m.Member.Name == "DefaultBindMode")?.Value?.ToString()
				?? ambientDefaultBindMode;

			if (definedMode == null)
			{
				return null;
			}
			else if (!IsValid(definedMode))
			{
				throw new XamlGenerationException("Invalid value specified for attribute 'DefaultBindMode', accepted values are 'OneWay', 'OneTime', or 'TwoWay'", xamlObjectDefinition);
			}
			else
			{
				_currentDefaultBindMode.Push(definedMode);
				return new DisposableAction(() => _currentDefaultBindMode.Pop());
			}

			bool IsValid(string mode)
			{
				switch (mode)
				{
					case "OneWay":
					case "OneTime":
					case "TwoWay":
						return true;
					default:
						return false;
				}
			}
		}

		/// <summary>
		/// Android views hosted as object content (e.g. ContentControl.Content) need a Context to be constructed.
		/// </summary>
		private string GenerateConstructorParameters(INamedTypeSymbol? type)
		{
			if (IsType(type, Generation.AndroidViewSymbol.Value))
			{
				var hasContextConstructor = type.Constructors.Any(c => c.Parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(c.Parameters[0].Type, Generation.AndroidContentContextSymbol.Value));

				if (hasContextConstructor)
				{
					return "(global::Uno.UI.ContextHelper.Current)";
				}
			}

			return "";
		}

		private bool HasCustomInitializer(INamedTypeSymbol? propertyType)
		{
			if (propertyType != null)
			{
				propertyType = FindUnderlyingType(propertyType);
				if (propertyType.TypeKind == TypeKind.Enum)
				{
					return true;
				}

				switch (propertyType.SpecialType)
				{
					case SpecialType.System_Int32:
					case SpecialType.System_Single:
					case SpecialType.System_Int64:
					case SpecialType.System_Int16:
					case SpecialType.System_Byte:
					case SpecialType.System_Double:
					case SpecialType.System_String:
					case SpecialType.System_Boolean:
						return true;
				}

				switch (propertyType.GetFullyQualifiedTypeExcludingGlobal())
				{
					case XamlConstants.Types.Thickness:
					case XamlConstants.Types.FontFamily:
					case XamlConstants.Types.FontWeight:
					case XamlConstants.Types.GridLength:
					case XamlConstants.Types.CornerRadius:
					case XamlConstants.Types.Brush:
					case XamlConstants.Types.Duration:
					case "UIKit.UIColor":
					case "Windows.UI.Color":
					case "Color":
					case "Microsoft.UI.Xaml.Media.ImageSource":
						return true;
				}
			}

			return false;
		}

		private void BuildInitializer(IIndentedStringBuilder writer, XamlObjectDefinition xamlObjectDefinition, XamlMemberDefinition? owner)
		{
			TryAnnotateWithGeneratorSource(writer);
			var initializer = xamlObjectDefinition.Members.First(m => m.Member.Name == "_Initialization");

			if (IsPrimitive(xamlObjectDefinition))
			{
				if (xamlObjectDefinition.Type.Name == "Double" || xamlObjectDefinition.Type.Name == "Single")
				{
					if (initializer.Value == null)
					{
						throw new XamlGenerationException($"Initializer value for '{xamlObjectDefinition.Type.Name}' cannot be empty", xamlObjectDefinition);
					}

					writer.AppendLineInvariantIndented("{0}", GetFloatingPointLiteral(initializer.Value.ToString() ?? "", GetType(xamlObjectDefinition.Type), owner, xamlObjectDefinition));
				}
				else if (xamlObjectDefinition.Type.Name == "Boolean")
				{
					if (initializer.Value == null)
					{
						throw new XamlGenerationException($"Initializer value for '{xamlObjectDefinition.Type.Name}' cannot be empty", xamlObjectDefinition);
					}

					writer.AppendLineInvariantIndented("{1}", xamlObjectDefinition.Type.Name, initializer.Value.ToString()?.ToLowerInvariant());
				}
				else
				{
					writer.AppendLineInvariantIndented("{1}", xamlObjectDefinition.Type.Name, initializer.Value);
				}
			}
			else if (IsString(xamlObjectDefinition))
			{
				writer.AppendLineInvariantIndented("\"{1}\"", xamlObjectDefinition.Type.Name, DoubleEscape(initializer.Value?.ToString()));
			}
			else
			{
				writer.AppendLineInvariantIndented("new {0}({1})", GetGlobalizedTypeName(xamlObjectDefinition.Type.Name), initializer.Value);
			}
		}

		private string GetFloatingPointLiteral(string memberValue, INamedTypeSymbol type, XamlMemberDefinition? owner, IXamlLocation location)
		{
			var name = ValidatePropertyType(type, owner);

			var isDouble = IsDouble(name);

			if (memberValue.Equals("Infinity", StringComparison.Ordinal))
			{
				// WinUI is case sensitive here.
				return isDouble ? "double.PositiveInfinity" : "float.PositiveInfinity";
			}
			else if (memberValue.Equals("-Infinity", StringComparison.Ordinal))
			{
				// WinUI is case sensitive here.
				return isDouble ? "double.NegativeInfinity" : "float.NegativeInfinity";
			}
			else if (memberValue.EndsWith("nan", StringComparison.OrdinalIgnoreCase) || memberValue.Equals("auto", StringComparison.OrdinalIgnoreCase))
			{
				return "{0}.NaN".InvariantCultureFormat(isDouble ? "double" : "float");
			}
			else if (memberValue.EndsWith("positiveinfinity", StringComparison.OrdinalIgnoreCase))
			{
				return "{0}.PositiveInfinity".InvariantCultureFormat(isDouble ? "double" : "float");
			}
			else if (memberValue.EndsWith("negativeinfinity", StringComparison.OrdinalIgnoreCase))
			{
				return "{0}.NegativeInfinity".InvariantCultureFormat(isDouble ? "double" : "float");
			}
			else if (memberValue.EndsWith("px", StringComparison.OrdinalIgnoreCase))
			{
				return "{0}{1}".InvariantCultureFormat(memberValue.TrimEnd("px"), isDouble ? "d" : "f");
			}

			// UWP's Xaml parsing ignores curly brackets at beginning and end of a double literal
			memberValue = memberValue.Trim('{', '}');

			if (isDouble)
			{
				// UWP does that for double but not for float.
				memberValue = IgnoreStartingFromFirstSpaceIgnoreLeading(memberValue);
			}

			// Validate that the value is a valid number
			if (!double.TryParse(memberValue, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
			{
				var typeName = isDouble ? "Double" : "Single";
				AddError($"Invalid {typeName} value '{memberValue}'", location);
				return isDouble ? "0d" : "0f";
			}

			return "{0}{1}".InvariantCultureFormat(memberValue, isDouble ? "d" : "f");
		}

		private static string IgnoreStartingFromFirstSpaceIgnoreLeading(string value)
		{
			var span = value.AsSpan().TrimStart();

			var firstWhitespace = -1;
			for (int i = 0; i < span.Length; i++)
			{
				if (char.IsWhiteSpace(span[i]))
				{
					firstWhitespace = i;
					break;
				}
			}

			return firstWhitespace == -1
				? value
				: span.Slice(0, firstWhitespace).ToString();
		}

		private string ValidatePropertyType(INamedTypeSymbol propertyType, XamlMemberDefinition? owner)
		{
			var displayString = propertyType.GetFullyQualifiedTypeExcludingGlobal();
			if (IsDouble(displayString) &&
				owner != null && (
				owner.Member.Name == "Width" ||
				owner.Member.Name == "Height" ||
				owner.Member.Name == "MinWidth" ||
				owner.Member.Name == "MinHeight" ||
				owner.Member.Name == "MaxWidth" ||
				owner.Member.Name == "MaxHeight"
				))
			{
				return "float";
			}

			return displayString;
		}

		private NameScope CurrentScope
			=> _scopeStack.Peek();

		private IDisposable Scope(string? @namespace, string className, bool isSubclass = false)
		{
			_scopeStack.Push(new NameScope(ImmutableStack.Create(_scopeStack.ToArray()), _fileUniqueId, @namespace ?? string.Empty, className) { IsSubclass = isSubclass });

			return new DisposableAction(() => _scopeStack.Pop());
		}

		private ComponentDefinition GetOrAddComponentForCurrentScope(XamlObjectDefinition objectDefinition)
		{
			if (CurrentScope.Components.FirstOrDefault(x => x.XamlObject == objectDefinition) is not { } component)
			{
				component = AddComponentForCurrentScope(objectDefinition);
			}

			return component;
		}

		private ComponentDefinition AddComponentForCurrentScope(XamlObjectDefinition objectDefinition)
		{
			// Prefix with the run ID so that we can leverage the removal of fields/properties during HR sessions
			var componentDefinition = new ComponentDefinition(
				objectDefinition,
				IsWeakReference: true,
				$"_component_{CurrentScope.ComponentCount}");
			CurrentScope.Components.Add(componentDefinition);

			if (CurrentXLoadScope is { } xLoadScope)
			{
				CurrentXLoadScope.Components.Add(new ComponentEntry(componentDefinition.MemberName, objectDefinition));
			}

			return componentDefinition;
		}

		private ComponentDefinition AddComponentForParentScope(XamlObjectDefinition objectDefinition)
		{
			// Add the element stub as a strong reference, so that the
			// stub can be brought back if the loaded state changes.
			var component = new ComponentDefinition(
				objectDefinition,
				IsWeakReference: false,
				$"_component_{CurrentScope.ComponentCount}");
			CurrentScope.Components.Add(component);

			if (_xLoadScopeStack.Count > 1)
			{
				var parent = _xLoadScopeStack.Skip(1).First();

				parent.Components.Add(new ComponentEntry(CurrentScope.Components.Last().MemberName, objectDefinition));
			}

			return component;
		}

		private void RegisterXBindEventInitializer(string methodName, Action<string, IIndentedStringBuilder> build)
		{
			var definition = new XBindEventInitializerDefinition(methodName, build);

			CurrentScope.xBindEventsHandlers.Add(definition);
			CurrentScope.RegisterMethod(methodName, build);

			if (CurrentXLoadScope is { } xLoadScope)
			{
				xLoadScope.xBindEventsHandlers.Add(definition);
			}
		}

		private XLoadScope? CurrentXLoadScope
			=> _xLoadScopeStack.Count != 0 ? _xLoadScopeStack.Peek() : null;

		private IDisposable XLoadScope()
		{
			_xLoadScopeStack.Push(new XLoadScope());

			return new DisposableAction(() => _xLoadScopeStack.Pop());
		}

		private string? CurrentResourceOwner
			=> _resourceOwner != 0 ? $"__ResourceOwner_{_resourceOwner.ToString(CultureInfo.InvariantCulture)}" : null;

		private string CurrentResourceOwnerName
			=> CurrentResourceOwner ?? "this";

		/// <summary>
		/// The current resource owner when it only exists as a lambda or method parameter, and is
		/// therefore invisible to the class-level ApplyTo_* methods the apply blocks are hoisted into.
		/// Such an owner has to be forwarded to them explicitly.
		/// </summary>
		private string? LocalResourceOwner
			=> _resourceOwner != _fieldBackedResourceOwner ? CurrentResourceOwner : null;

		/// <summary>
		/// Pushes a ResourceOwner variable name onto the stack
		/// </summary>
		/// <remarks>
		/// The ResourceOwner scope is used to propagate the top-level owner of the resources
		/// in order for FrameworkTemplates contents to access the code-behind context, without
		/// causing circular references and case memory leaks.
		/// </remarks>
		/// <param name="declaredAsField">
		/// Set when the owner is also stored in a field of the generated class, which keeps it reachable
		/// from the class-level methods. Otherwise it lives only for the duration of a lambda or method.
		/// </param>
		private IDisposable ResourceOwnerScope(bool declaredAsField = false)
		{
			_resourceOwner++;

			var previousFieldBacked = _fieldBackedResourceOwner;
			if (declaredAsField)
			{
				_fieldBackedResourceOwner = _resourceOwner;
			}

			return new DisposableAction(() =>
			{
				_fieldBackedResourceOwner = previousFieldBacked;
				_resourceOwner--;
			});
		}

		/// <summary>
		/// If flag is set, decorate the generated code with a marker of the current method. Useful for pinpointing the source of a bug or other undesired behavior.
		/// </summary>
		private IIndentedStringBuilder TryAnnotateWithGeneratorSource(IIndentedStringBuilder writer, string? suffix = null, [CallerMemberName] string? callerName = null, [CallerLineNumber] int lineNumber = 0)
		{
			if (_shouldAnnotateGeneratedXaml)
			{
				writer.Append(GetGeneratorSourceAnnotation(callerName, lineNumber, suffix));
			}

			return writer;
		}

		private void TryAnnotateWithGeneratorSource(ref string str, string? suffix = null, [CallerMemberName] string? callerName = null, [CallerLineNumber] int lineNumber = 0)
		{
			if (_shouldAnnotateGeneratedXaml && str != null)
			{
				str = GetGeneratorSourceAnnotation(callerName, lineNumber, suffix) + str;
			}
		}

		private static string GetGeneratorSourceAnnotation(string? callerName, int lineNumber, string? suffix)
		{
			if (suffix != null)
			{
				suffix = "-" + suffix;
			}
			return "/*{0} L:{1}{2}*/".InvariantCultureFormat(callerName, lineNumber, suffix);
		}

		private IDisposable LogicalScope(XamlObjectDefinition o)
		{
			_logicalScopeStack.Push(new(o));

			return new DisposableAction(() => _logicalScopeStack.Pop());
		}
	}
}
