using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Build.Logging;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.MSBuild;
using Uno.Extensions;
using Uno.WinAppSDKSyncGenerator.Helpers;

namespace Uno.WinAppSDKSyncGenerator
{
	abstract class Generator
	{
		internal const string CSharpLangVersion = "13.0";
		private static IEnumerable<PortableExecutableReference> _winuiReferences;

		protected const string AndroidDefine = "__ANDROID__";
		protected const string iOSDefine = "__IOS__";
		protected const string tvOSDefine = "__TVOS__";
		protected const string NetStdReferenceDefine = "__NETSTD_REFERENCE__";
		protected const string WasmDefine = "__WASM__";
		protected const string SkiaDefine = "__SKIA__";

		private const string BaseXamlNamespace = "Microsoft.UI.Xaml";

		/// <summary>
		/// Types whose hand-written partial class inherits from a collection base class
		/// (DependencyObjectCollection&lt;T&gt; or List&lt;T&gt;), which already provides
		/// IList&lt;T&gt;/ICollection&lt;T&gt;/IEnumerable&lt;T&gt; implementations.
		/// The generator must not emit NotImplemented stubs for these collection interfaces
		/// or their member methods/properties, as they would hide the working base class methods.
		/// The generator's FindMatchingMethod fails to match inherited generic methods
		/// (e.g., Add(T) when T is substituted), so these types need explicit skipping.
		/// </summary>
		private static readonly HashSet<string> _skipCollectionInterfaceImplementationTypes = new()
		{
			BaseXamlNamespace + ".SetterBaseCollection",
			BaseXamlNamespace + ".DependencyObjectCollection",
			BaseXamlNamespace + ".Documents.BlockCollection",
			BaseXamlNamespace + ".Input.KeyboardAcceleratorCollection",
			BaseXamlNamespace + ".Media.Animation.ColorKeyFrameCollection",
			BaseXamlNamespace + ".Media.Animation.DoubleKeyFrameCollection",
			BaseXamlNamespace + ".Media.Animation.ObjectKeyFrameCollection",
			BaseXamlNamespace + ".Media.Animation.TimelineCollection",
			BaseXamlNamespace + ".Media.GeometryCollection",
			BaseXamlNamespace + ".Media.GradientStopCollection",
			BaseXamlNamespace + ".Media.PathFigureCollection",
			BaseXamlNamespace + ".Media.PathSegmentCollection",
			BaseXamlNamespace + ".Media.Animation.TransitionCollection",
			BaseXamlNamespace + ".Media.DoubleCollection",
		};

		/// <summary>
		/// Types whose generated partial must not restate the WinUI base class, because Uno's
		/// hand-written hierarchy diverges and a second, conflicting base clause is a CS0263.
		/// Most of this list came from the pre-7.0 native view hierarchy and became obsolete with
		/// the native drop — only genuine divergences belong here.
		/// </summary>
		private static readonly string[] _skipBaseTypes = new[]
		{
			// Uno inserts CalendarViewBaseItem, which WinUI does not project, between the item and Control.
			BaseXamlNamespace + ".Controls.CalendarViewDayItem",
			// Uno inserts hidden public abstract ListViewBaseItem / ListViewBaseItemPresenter / ListViewBaseItemTemplateSettings
			// bases, which WinUI hides from its IDL (same shape as CalendarViewBaseItem).
			BaseXamlNamespace + ".Controls.ListViewItem",
			BaseXamlNamespace + ".Controls.GridViewItem",
			BaseXamlNamespace + ".Controls.Primitives.ListViewItemPresenter",
			BaseXamlNamespace + ".Controls.Primitives.GridViewItemPresenter",
			BaseXamlNamespace + ".Controls.Primitives.ListViewItemTemplateSettings",
			BaseXamlNamespace + ".Controls.Primitives.GridViewItemTemplateSettings",
			// Same for the hidden public abstract ListViewBaseItemAutomationPeer.
			BaseXamlNamespace + ".Automation.Peers.ListViewItemAutomationPeer",
			BaseXamlNamespace + ".Automation.Peers.GridViewItemAutomationPeer",
			// Uno hosts CarouselPanel on ModernCollectionBasePanel; it has no OrientedVirtualizingPanel-based port.
			BaseXamlNamespace + ".Controls.Primitives.CarouselPanel",
			// Uno hosts ItemsStackPanel and ItemsWrapGrid on ModernCollectionBasePanel, the same as CarouselPanel.
			BaseXamlNamespace + ".Controls.ItemsStackPanel",
			BaseXamlNamespace + ".Controls.ItemsWrapGrid",
			// Until it is ported (#26974), VirtualizingStackPanel stacks on ModernCollectionBasePanel too.
			BaseXamlNamespace + ".Controls.VirtualizingStackPanel",
			// Uno's RelativeSource is not a DependencyObject and carries Mode as a plain property.
			BaseXamlNamespace + ".Data.RelativeSource",
			// Uno's WebView2 derives from Control to reuse templating; WinUI derives from FrameworkElement.
			"Microsoft.UI.Xaml.Controls.WebView2",
			// In Uno DependencyObjectCollection derives from DependencyObjectCollection<DependencyObject>, which
			// carries the DependencyObject base and the IList implementation; emitting the metadata
			// DependencyObject base here would clash with that hand-written hierarchy.
			BaseXamlNamespace + ".DependencyObjectCollection",
		};

		// Native/WASM symbols come from Uno.WinRT after the 7.0 native drop: it still ships per-platform
		// binaries and references Uno.UI.Dispatching and Uno.Foundation, so its compilation transitively
		// resolves the Uno.WinRT / Uno.UI.Dispatching / Uno.Foundation symbols the generator needs.
		private Compilation _iOSCompilation;
		private Compilation _tvOSCompilation;
		private Compilation _androidCompilation;
		private INamedTypeSymbol _iOSBaseSymbol;
		private INamedTypeSymbol _tvOSBaseSymbol;
		private INamedTypeSymbol _androidBaseSymbol;
		private static Compilation s_referenceCompilation;

		private Compilation _netstdReferenceCompilation;
		private Compilation _netstdReferenceCompositionCompilation;
		private Compilation _wasmCompilation;
		private Compilation _skiaCompilation;
		private Compilation _skiaCompositionCompilation;

		private ISymbol _dependencyPropertySymbol;
		protected ISymbol FlagsAttributeSymbol { get; private set; }
		protected List<string> MissingEnumMembers { get; set; }
		protected ISymbol UIElementSymbol { get; private set; }
		private static string MSBuildBasePath;

		/// <summary>
		/// Whether the type currently being generated targets a library that still ships more than
		/// the Skia flavor (Uno.WinRT / Uno.Foundation / Uno.UI.Dispatching). For the Skia-only
		/// libraries (Uno.UI, Uno.UI.Composition) neither the native
		/// (__ANDROID__/__IOS__/__TVOS__/__WASM__) nor the __NETSTD_REFERENCE__ symbol can be
		/// defined after 7.0, so the generated stubs must not reference them. Set from
		/// <see cref="ShouldEmitNonSkiaDefines"/> in <see cref="GetAllSymbols"/>.
		/// </summary>
		protected bool CurrentTypeEmitsNonSkiaDefines { get; private set; } = true;

		static Generator()
		{
			RegisterAssemblyLoader();
			Directory.SetCurrentDirectory(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location));
			InitializeRoslyn();
		}

		public virtual async Task Build()
		{
			const string referencesPath = @"..\..\..\Uno.WinAppSDKSyncGenerator.References\references.txt";
			s_referenceCompilation ??= await LoadWinAppSDKReferenceProject(referencesPath);

			_dependencyPropertySymbol = s_referenceCompilation.GetTypeByMetadataName(BaseXamlNamespace + ".DependencyProperty");

			var topProject = @"..\..\..\Uno.UI\Uno.UI";

			// After the 7.0 native drop, Uno.UI no longer has native/WASM heads. The libraries that
			// still ship per-platform binaries are Uno.WinRT, Uno.Foundation and Uno.UI.Dispatching.
			// Uno.WinRT references the other two, so its native/WASM compilation transitively resolves
			// all three sets of symbols.
			var platformProject = @"..\..\..\Uno.WinRT\Uno.WinRT";

			_iOSCompilation = await LoadProject($@"{platformProject}.netcoremobile.csproj", "net10.0-ios26.0");
			_tvOSCompilation = await LoadProject($@"{platformProject}.netcoremobile.csproj", "net10.0-tvos26.0");
			_androidCompilation = await LoadProject($@"{platformProject}.netcoremobile.csproj", "net10.0-android");

			// Skia comes from Uno.UI, which carries the WinRT trio's symbols transitively. The UI
			// layer has no Reference head anymore (Skia is its compile reference), so the Reference
			// surface comes from Uno.WinRT instead.
			_netstdReferenceCompilation = await LoadProject($@"{platformProject}.Reference.csproj", "net10.0");
			_wasmCompilation = await LoadProject($@"{platformProject}.Wasm.csproj", "net10.0");
			_skiaCompilation = await LoadProject($@"{topProject}.csproj", "net10.0");
			_skiaCompositionCompilation = await LoadProject($@"..\..\..\Uno.UI.Composition\Uno.UI.Composition.csproj", "net10.0");
			_netstdReferenceCompositionCompilation = _skiaCompositionCompilation;

			_iOSBaseSymbol = _iOSCompilation.GetTypeByMetadataName("UIKit.UIView");
			_tvOSBaseSymbol = _tvOSCompilation.GetTypeByMetadataName("UIKit.UIView");
			_androidBaseSymbol = _androidCompilation.GetTypeByMetadataName("Android.Views.View");

			FlagsAttributeSymbol = s_referenceCompilation.GetTypeByMetadataName("System.FlagsAttribute");
			UIElementSymbol = s_referenceCompilation.GetTypeByMetadataName(BaseXamlNamespace + ".UIElement");

			var winuiReferenceDisplays = _winuiReferences.Select(r => r.Display).ToArray();
			foreach (var reference in s_referenceCompilation.ExternalReferences)
			{
				if (s_referenceCompilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol assembly && winuiReferenceDisplays.Contains(reference.Display))
				{
					if (ShouldGenerateForAssembly(assembly.Name))
					{
						foreach (var type in GetNamespaceTypes(assembly.Modules.First().GlobalNamespace))
						{
							if (!SkipNamespace(type) && type.DeclaredAccessibility == Accessibility.Public)
							{
								ProcessType(type, type.ContainingNamespace);
							}
						}
					}
				}
			}
		}

		private static bool ShouldGenerateForAssembly(string assemblyName)
		{
			switch (assemblyName)
			{
				case "Microsoft.InteractiveExperiences.Projection":
				case "Microsoft.WinUI":
				case "Microsoft.Web.WebView2.Core.Projection":
				case "Microsoft.Windows.AppLifecycle.Projection":
				case "Microsoft.Windows.ApplicationModel.Resources.Projection":
				case "Microsoft.Windows.PushNotifications.Projection":
				case "Microsoft.Windows.System.Power.Projection":
				case "Microsoft.WindowsAppRuntime.Bootstrap.Net":
				case "Microsoft.Windows.SDK.NET":
				case "WinRT.Runtime":
					return true;

				case "Microsoft.Windows.ApplicationModel.DynamicDependency.Projection":
				case "Microsoft.Windows.ApplicationModel.WindowsAppRuntime.Projection":
				case "Microsoft.Windows.ApplicationModel.Background.Projection":
				case "Microsoft.Windows.AppNotifications.Builder.Projection":
				case "Microsoft.Windows.AppNotifications.Projection":
				case "Microsoft.Windows.BadgeNotifications.Projection":
				case "Microsoft.Windows.Foundation.Projection":
				case "Microsoft.Windows.Management.Deployment.Projection":
				case "Microsoft.Windows.Media.Capture.Projection":
				case "Microsoft.Windows.Security.AccessControl.Projection":
				case "Microsoft.Windows.Storage.Pickers.Projection":
				case "Microsoft.Windows.Storage.Projection":
				case "Microsoft.Windows.System.Projection":
				case "Microsoft.Windows.Widgets.Projection":
				case "Microsoft.Security.Authentication.OAuth.Projection":
					return false;

				default:
					// This can be hit if WinUI reference is updated to newer version that has new assemblies.
					// In this case, those new assemblies should be reviewed whether we should generate types for them or not.
					// You should also modify `GetNamespaceBasePath` to specify where types from this assemblies should be generated.
					throw new InvalidOperationException($"Unexpected assembly name '{assemblyName}'");
			}
		}

		// Namespace prefixes that are excluded from sync generation because they are
		// Windows-only, deprecated, or otherwise have no cross-platform implementation
		// path on Uno. A prefix match also covers sub-namespaces.
		//
		// - To re-enable a namespace, remove (or comment out) its entry below and
		//   run the sync generator.
		// - When a new WinUI / Windows SDK version surfaces additional Windows-only
		//   APIs, add the namespace prefix here with a short rationale.
		private static readonly string[] _excludedNamespacePrefixes = new[]
		{
			// --- Windows-only / deprecated app-model APIs ---
			"Windows.UI.Core.AnimationMetrics",                 // Win8 system animation metrics
			"Windows.Web.Http.Diagnostics",                     // ETW HTTP diagnostics (Windows ETW)
			"Windows.ApplicationModel.Resources.Management",    // PRI resource packaging
			"Windows.ApplicationModel.Calls.Background",        // Dialer / VoIP background tasks
			"Windows.ApplicationModel.CommunicationBlocking",   // Call / SMS blocking
			"Windows.ApplicationModel.Search.Core",             // Win8 Charms search suggestions
			"Windows.ApplicationModel.SocialInfo",              // People Hub social providers (+ .Provider)
			"Windows.ApplicationModel.Preview.InkWorkspace",    // Windows Ink workspace host
			"Windows.ApplicationModel.Preview.Notes",           // Sticky Notes app host
			"Windows.Management.Deployment.Preview",            // MSIX deployment preview
			"Windows.Security.Isolation",                       // Windows Sandbox / WDAG
			"Windows.System.Update",                            // Windows IoT Core update service
			"Windows.Perception.Automation.Core",               // HoloLens simulation test APIs

			// --- IoT hardware (Windows 10 IoT Core only) ---
			"Windows.Devices.Adc",                              // covers Adc.Provider
			"Windows.Devices.Gpio",                             // covers Gpio.Provider
			"Windows.Devices.I2c",                              // covers I2c.Provider
			"Windows.Devices.Pwm",                              // covers Pwm.Provider
			"Windows.Devices.Spi",                              // covers Spi.Provider
			"Windows.Devices.Custom",                           // Custom device driver access
			"Windows.Devices.Portable",                         // WPD removable storage
			"Windows.Devices.Scanners",                         // WIA scanners

			// --- Gaming / Xbox (platform-locked services) ---
			"Windows.Gaming.Input.Preview",                     // Preview XInput extensions (Windows.Gaming.Input root stays)
			"Windows.Gaming.Preview",                           // covers Preview.GamesEnumeration
			"Windows.Gaming.XboxLive",                          // covers XboxLive.Storage
			"Windows.Networking.XboxLive",                      // Xbox Live secure sockets
			"Windows.Media.AppBroadcasting",                    // Game Bar broadcasting
			"Windows.Media.AppRecording",                       // Game Bar clip recording

			// --- AI / Maps / 3D printing / playlists (Windows-only services) ---
			"Windows.AI.MachineLearning",                       // Windows ML / DirectML (+ .Preview)
			"Windows.Services.Maps.Guidance",                   // Windows Maps guidance
			"Windows.Services.Maps.LocalSearch",                // Windows Maps local search
			"Windows.Services.TargetedContent",                 // Windows consumer-experience targeting
			"Windows.Graphics.Printing3D",                      // 3D Print pipeline
			"Windows.Media.Playlists",                          // WPL / ZPL playlist files
		};

		private static bool SkipNamespace(INamedTypeSymbol namedTypeSymbol)
		{
			var @namespace = namedTypeSymbol.ContainingNamespace.ToDisplayString();

			foreach (var prefix in _excludedNamespacePrefixes)
			{
				if (@namespace == prefix ||
					@namespace.StartsWith(prefix + ".", StringComparison.Ordinal))
				{
					return true;
				}
			}

			if (@namespace.StartsWith("Microsoft.UI.Input.Experimental", StringComparison.Ordinal))
			{
				// Skip Microsoft.UI.Input.Experimental as it is not part of WinAppSDK desktop APIs
				return true;
			}
			else if (@namespace.StartsWith("ABI.", StringComparison.Ordinal))
			{
				return true;
			}
			else if (@namespace.StartsWith("Microsoft.Windows.", StringComparison.Ordinal)
				&& !@namespace.StartsWith("Microsoft.Windows.ApplicationModel.Resources", StringComparison.Ordinal)
				&& !@namespace.StartsWith("Microsoft.Windows.AppLifecycle", StringComparison.Ordinal))
			{
				// Historically, before https://github.com/unoplatform/uno/pull/13867, WinUI generation was not correct.
				// With this PR, new types in Microsoft.Windows. started to be generated. (e.g, Microsoft.Windows.ApplicationModel.DynamicDependency.PackageVersion)
				// We want to minimize the changes from #13867, so we skip this namespace, maintaining the old behavior.
				// We should revise in the future whether we want to include these types.
				// NOTE: Microsoft.Windows.ApplicationModel.Resources and Microsoft.Windows.AppLifecycle are explicitly allowed as they were previously generated.
				return true;
			}
			else if (@namespace == "WinRT")
			{
				return true;
			}
			else if (@namespace == "WinRT.Interop")
			{
				return namedTypeSymbol.Name is
					"IUnknownVftbl" or
					"IWeakReference" or
					"IWeakReferenceSource" or
					"IActivationFactory" or
					"IAgileObject" ||
					namedTypeSymbol.Name[0] == '_';
			}

			return false;
		}

		protected abstract void ProcessType(INamedTypeSymbol type, INamespaceSymbol ns);

		private static void InitializeRoslyn()
		{
			// MSBuildWorkspace resolves its MSBuild assemblies from the .NET SDK base path,
			// so the sync tool only needs `dotnet` on PATH — Visual Studio / Developer Command
			// Prompt is not required.
			var result = ProcessHelper.RunProcess("dotnet.exe", "--info");

			if (result.exitCode != 0)
			{
				throw new InvalidOperationException($"Unable to find dotnet SDK base path (Exit code: {result.exitCode})");
			}

			var reader = new StringReader(result.output);
			while (reader.ReadLine() is string line)
			{
				if (line.Contains("Base Path:"))
				{
					MSBuildBasePath = line.Substring(line.IndexOf(':') + 1).Trim();
					return;
				}
			}

			throw new InvalidOperationException($"Unable to find dotnet SDK base path in:\n {result.output}");
		}

		protected string GetNamespaceBasePath(INamedTypeSymbol type)
		{
			if (type.Name == "CreateFromStringAttribute")
			{
				return @"..\..\..\Uno.WinRT\Generated\3.0.0.0";
			}

			var @namespace = type.ContainingNamespace.ToString();
			// Microsoft.UI.Content shares Composition's WinAppSDK assembly (Microsoft.InteractiveExperiences.Projection),
			// and ContentIsland depends on Composition types, so both are hosted in Uno.UI.Composition.
			if (@namespace.StartsWith("Microsoft.UI.Composition", StringComparison.Ordinal) ||
				@namespace.StartsWith("Microsoft.UI.Content", StringComparison.Ordinal))
			{
				return @"..\..\..\Uno.UI.Composition\Generated\3.0.0.0";
			}
			else if (@namespace.StartsWith("Microsoft.UI.Dispatching", StringComparison.Ordinal))
			{
				return @"..\..\..\Uno.UI.Dispatching\Generated\3.0.0.0";
			}
			// The PointerPoint family lives in Uno.WinRT (Uno.UI.Composition must reference it),
			// unlike the rest of Microsoft.UI.Input which stays in Uno.UI.
			else if (@namespace == "Microsoft.UI.Input"
				&& type.Name is "PointerPoint" or "PointerPointProperties" or "PointerUpdateKind" or "IPointerPointTransform" or "PointerDeviceType")
			{
				return @"..\..\..\Uno.WinRT\Generated\3.0.0.0";
			}
			// Microsoft.UI.Input: the WinAppSDK assembly is Microsoft.InteractiveExperiences.Projection
			// (would route to Uno.WinRT), but the remaining hand-written impls (GestureRecognizer,
			// InputCursor, InputNonClientPointerSource, ...) depend on Uno.UI.Composition and
			// Microsoft.UI.Windowing types, so the projection is intentionally hosted in Uno.UI.
			// Microsoft.UI.Xaml.Automation: assembly is Microsoft.WinUI, which already routes to Uno.UI
			// via the switch below; this branch is redundant but kept for explicitness.
			else if (@namespace.StartsWith("Microsoft.UI.Input", StringComparison.Ordinal) ||
				@namespace.StartsWith("Microsoft.UI.Xaml.Automation", StringComparison.Ordinal))
			{
				return @"..\..\..\Uno.UI\Generated\3.0.0.0";
			}
			else if (@namespace.StartsWith("Windows.Foundation.Collections", StringComparison.Ordinal) ||
				@namespace.StartsWith("Windows.Foundation.Metadata", StringComparison.Ordinal))
			{
				return @"..\..\..\Uno.Foundation\Generated\2.0.0.0";
			}

			if (type.Name.Contains("AsyncAction", StringComparison.Ordinal) ||
				type.Name.Contains("AsyncOperation", StringComparison.Ordinal) ||
				type.Name is
					"IAsyncInfo" or
					"AsyncStatus" or
					"Deferral" or
					"DeferralCompletedHandler" or
					"TypedEventHandler" or
					"FoundationContract" or
					"PropertyValue" or
					"IPropertyValue" or
					"PropertyType" or
					"IStringable" or
					"IReferenceArray")
			{
				return @"..\..\..\Uno.Foundation\Generated\2.0.0.0";
			}

			switch (type.ContainingAssembly.Name)
			{
				case "Microsoft.InteractiveExperiences.Projection":
				case "Microsoft.Windows.ApplicationModel.Resources.Projection":
				case "Microsoft.Windows.AppLifecycle.Projection":
				case "Microsoft.Windows.PushNotifications.Projection":
				case "Microsoft.Windows.System.Power.Projection":
				case "Microsoft.WindowsAppRuntime.Bootstrap.Net":
				case "Microsoft.Windows.SDK.NET":
					return @"..\..\..\Uno.WinRT\Generated\3.0.0.0";

				case "WinRT.Runtime":
					return @"..\..\..\Uno.Foundation\Generated\2.0.0.0";

				case "Microsoft.WinUI":
					return @"..\..\..\Uno.UI\Generated\3.0.0.0";

				// WinUI ships WebView2.Core as a separate package, which Uno has no counterpart for.
				// CoreWebView2 is backed by the WebView2 control's native hosting, so it lives with the control.
				case "Microsoft.Web.WebView2.Core.Projection":
					return @"..\..\..\Uno.UI\Generated\3.0.0.0";

				default:
					throw new InvalidOperationException($"Unknown assembly '{type.ContainingAssembly.Name}'.");
			}
		}

		/// <summary>
		/// Non-Skia symbols are only generated for the libraries that still ship more than the Skia
		/// flavor — Uno.WinRT, Uno.Foundation and Uno.UI.Dispatching, which keep both their native
		/// heads and their Reference head. The Skia-only libraries (Uno.UI, Uno.UI.Composition)
		/// render through Skia on all targets after 7.0 and lost their Reference head with the
		/// fold, so their generated stubs must reference neither
		/// __ANDROID__/__IOS__/__TVOS__/__WASM__ nor __NETSTD_REFERENCE__.
		/// </summary>
		private bool ShouldEmitNonSkiaDefines(INamedTypeSymbol type)
		{
			// GetNamespaceBasePath returns one of a closed set of compile-time literals, never a
			// filesystem-derived path, so the backslashes below are matched against this file's own
			// constants and are unaffected by the host OS separator or the repository location.
			var basePath = GetNamespaceBasePath(type);
			return basePath.Contains(@"\Uno.WinRT\", StringComparison.Ordinal)
				|| basePath.Contains(@"\Uno.Foundation\", StringComparison.Ordinal)
				|| basePath.Contains(@"\Uno.UI.Dispatching\", StringComparison.Ordinal);
		}

		protected class PlatformSymbols<T> where T : ISymbol
		{
			public T AndroidSymbol;
			public T IOSSymbol;
			public T TvOSSymbol;
			public T UAPSymbol;
			public T NetStdReferenceSymbol;
			public T WasmSymbol;
			public T SkiaSymbol;

			private readonly bool _emitNonSkiaDefines;

			private ImplementedFor _implementedFor;
			public ImplementedFor ImplementedFor => _implementedFor;
			public ImplementedFor ImplementedForMain => ImplementedFor & ImplementedFor.Main;

			public PlatformSymbols(
				T androidType,
				T iOSType,
				T tvOSType,
				T netStdRerefenceType,
				T wasmType,
				T skiaType,
				T uapType,
				bool emitNonSkiaDefines = true
			)
			{
				_emitNonSkiaDefines = emitNonSkiaDefines;
				this.AndroidSymbol = androidType;
				this.IOSSymbol = iOSType;
				this.TvOSSymbol = tvOSType;
				this.UAPSymbol = uapType;
				this.NetStdReferenceSymbol = netStdRerefenceType;
				this.WasmSymbol = wasmType;
				this.SkiaSymbol = skiaType;

				if (IsImplemented(AndroidSymbol))
				{
					_implementedFor |= ImplementedFor.Android;
				}
				if (IsImplemented(IOSSymbol))
				{
					_implementedFor |= ImplementedFor.iOS;
				}
				if (IsImplemented(TvOSSymbol))
				{
					_implementedFor |= ImplementedFor.tvOS;
				}
				if (IsImplemented(NetStdReferenceSymbol))
				{
					_implementedFor |= ImplementedFor.NetStdReference;
				}
				if (IsImplemented(WasmSymbol))
				{
					_implementedFor |= ImplementedFor.WASM;
				}
				if (IsImplemented(SkiaSymbol))
				{
					_implementedFor |= ImplementedFor.Skia;
				}
			}

			public bool HasUndefined => GetRelevantPlatforms().Any(p => p.symbol is null);

			/// <summary>
			/// The (preprocessor define, platform symbol) pairs that participate in the generated
			/// stub for the current library. Skia-only libraries contribute Skia alone — see
			/// <see cref="Generator.ShouldEmitNonSkiaDefines"/>. The ordering is preserved to
			/// minimize diffs for Uno.WinRT/Uno.Foundation.
			/// </summary>
			private (string define, T symbol)[] GetRelevantPlatforms()
				=> _emitNonSkiaDefines
					? new (string define, T symbol)[]
					{
						(AndroidDefine, AndroidSymbol),
						(iOSDefine, IOSSymbol),
						(tvOSDefine, TvOSSymbol),
						(WasmDefine, WasmSymbol),
						(SkiaDefine, SkiaSymbol),
						(NetStdReferenceDefine, NetStdReferenceSymbol),
					}
					: new (string define, T symbol)[]
					{
						(SkiaDefine, SkiaSymbol),
					};

			public void AppendIf(IndentedStringBuilder b)
			{
				var defines = GetRelevantPlatforms()
					.Select(p => IsNotDefinedByUno(p.symbol) ? p.define : "false")
					.ToArray();

				using (b.Indent(-b.CurrentLevel))
				{
					b.AppendLineInvariant($"#if {defines.JoinBy(" || ")}");
				}
			}

			public string GenerateNotImplementedList()
				=> GetRelevantPlatforms()
					.Where(p => IsNotDefinedByUno(p.symbol))
					.Select(p => $"\"{p.define}\"")
					.JoinBy(", ");

			public bool IsNotImplementedInAllPlatforms()
				=> GetRelevantPlatforms().All(p => IsNotDefinedByUno(p.symbol));

			private static bool IsNotDefinedByUno(ISymbol symbol)
			{
				if (symbol == null) { return true; }
				if (symbol is not INamedTypeSymbol type) { return false; }

				var onlyGenerated = type.DeclaringSyntaxReferences.All(r => IsGeneratedFile(r.SyntaxTree.FilePath));
				return onlyGenerated;
			}

			internal static bool IsGeneratedFile(string filePath)
			{
				if (filePath.EndsWith(".g.cs", StringComparison.Ordinal))
				{
					return true;
				}
				if (filePath.Contains(@"Generated\3.0.0.0"))
				{
					return true;
				}
				if (filePath.Contains(@"Generated\2.0.0.0"))
				{
					return true;
				}

				return false;
			}

			private static bool IsImplemented(ISymbol symbol)
			{
				if (symbol == null) { return false; }
				if (symbol.GetAttributes().Any(a => a.AttributeClass.Name == "NotImplementedAttribute")) { return false; }
				if (IsNotDefinedByUno(symbol)) { return false; }

				return true;
			}
		}

		protected PlatformSymbols<INamedTypeSymbol> GetAllSymbols(INamedTypeSymbol uapType)
		{
			CurrentTypeEmitsNonSkiaDefines = ShouldEmitNonSkiaDefines(uapType);
			var name = uapType.ContainingNamespace + "." + uapType.MetadataName;
			var netstdCompilation = IsCompositionType(uapType) ? _netstdReferenceCompositionCompilation : _netstdReferenceCompilation;
			var skiaCompilation = IsCompositionType(uapType) ? _skiaCompositionCompilation : _skiaCompilation;
			return new PlatformSymbols<INamedTypeSymbol>(
				  androidType: _androidCompilation.GetTypeByMetadataName(name),
				  iOSType: _iOSCompilation.GetTypeByMetadataName(name),
				  tvOSType: _tvOSCompilation.GetTypeByMetadataName(name),
				  netStdRerefenceType: netstdCompilation.GetTypeByMetadataName(name),
				  wasmType: _wasmCompilation.GetTypeByMetadataName(name),
				  skiaType: skiaCompilation.GetTypeByMetadataName(name),
				  uapType: uapType,
				  emitNonSkiaDefines: CurrentTypeEmitsNonSkiaDefines
			  );
		}

		private static bool IsCompositionType(INamedTypeSymbol type)
			=> type.ContainingNamespace.ToDisplayString() is "Microsoft.UI.Composition" or "Windows.UI.Composition";

		protected PlatformSymbols<ISymbol> GetAllGetNonGeneratedMembers(PlatformSymbols<INamedTypeSymbol> types, string name, Func<IEnumerable<ISymbol>, ISymbol> filter, ISymbol uapSymbol = null)
		{
			if (name.StartsWith("global::", StringComparison.Ordinal))
			{
				// Sometimes, "global::" gets into the symbol name for explicitly implemented interface members.
				// Trying to get the non-generated member with "global::" will fail, so remove it.
				name = name.Substring("global::".Length);
			}

			var android = GetNonGeneratedMembers(types.AndroidSymbol, name);
			var ios = GetNonGeneratedMembers(types.IOSSymbol, name);
			var tvos = GetNonGeneratedMembers(types.TvOSSymbol, name);
			var netStdReference = GetNonGeneratedMembers(types.NetStdReferenceSymbol, name);
			var wasm = GetNonGeneratedMembers(types.WasmSymbol, name);
			var skia = GetNonGeneratedMembers(types.SkiaSymbol, name);

			return new PlatformSymbols<ISymbol>(
				androidType: filter(android),
				iOSType: filter(ios),
				tvOSType: filter(tvos),
				netStdRerefenceType: filter(netStdReference),
				wasmType: filter(wasm),
				skiaType: filter(skia),
				uapType: uapSymbol,
				emitNonSkiaDefines: CurrentTypeEmitsNonSkiaDefines
			);
		}

		protected PlatformSymbols<IMethodSymbol> GetAllMatchingMethods(PlatformSymbols<INamedTypeSymbol> types, IMethodSymbol method)
			=> new PlatformSymbols<IMethodSymbol>(
				androidType: FindMatchingMethod(types.AndroidSymbol, method),
				iOSType: FindMatchingMethod(types.IOSSymbol, method),
				tvOSType: FindMatchingMethod(types.TvOSSymbol, method),
				netStdRerefenceType: FindMatchingMethod(types.NetStdReferenceSymbol, method),
				wasmType: FindMatchingMethod(types.WasmSymbol, method),
				skiaType: FindMatchingMethod(types.SkiaSymbol, method),
				uapType: method,
				emitNonSkiaDefines: CurrentTypeEmitsNonSkiaDefines
			);

		protected PlatformSymbols<IPropertySymbol> GetAllMatchingPropertyMember(PlatformSymbols<INamedTypeSymbol> types, IPropertySymbol property)
			=> new PlatformSymbols<IPropertySymbol>(
				androidType: GetMatchingPropertyMember(types.AndroidSymbol, property),
				iOSType: GetMatchingPropertyMember(types.IOSSymbol, property),
				tvOSType: GetMatchingPropertyMember(types.TvOSSymbol, property),
				netStdRerefenceType: GetMatchingPropertyMember(types.NetStdReferenceSymbol, property),
				wasmType: GetMatchingPropertyMember(types.WasmSymbol, property),
				skiaType: GetMatchingPropertyMember(types.SkiaSymbol, property),
				uapType: property,
				emitNonSkiaDefines: CurrentTypeEmitsNonSkiaDefines
			);

		protected PlatformSymbols<ISymbol> GetAllMatchingEvents(PlatformSymbols<INamedTypeSymbol> types, IEventSymbol eventMember)
			=> GetAllGetNonGeneratedMembers(types, eventMember.Name, q => q.FirstOrDefault(e => SymbolMatchingHelpers.AreMatching(eventMember, e)), eventMember);

		protected bool SkippedType(INamedTypeSymbol type)
		{
			var v = type.ToString();
			switch (v)
			{
				case "Windows.Foundation.IAsyncOperation<TResult>":
					// Skipped to include generic variance.
					return true;

				case "Windows.Foundation.Collections.ValueSet":
					// Skipped to include nullable annotations.
					return true;

				case BaseXamlNamespace + ".Controls.UIElementCollection":
					// UIElementCollection.GetEnumerator returns List<View>.Enumerator in Uno,
					// where WinUI returns IEnumerator<UIElement>. Aligning it would allocate on
					// every visual-tree enumeration, so the type stays skipped.
					return true;

				case BaseXamlNamespace + ".Media.FontFamily":
				case BaseXamlNamespace + ".Controls.IconElement":
				case BaseXamlNamespace + ".Data.ICollectionView":
					// Skipped because the reported interfaces are mismatched.
					return true;

				case "Windows.UI.ViewManagement.InputPane":
				case "Windows.UI.ViewManagement.InputPaneVisibilityEventArgs":
				case "Windows.UI.ViewManagement.InputPaneInterop":
					// Uno hosts InputPane in Uno.UI because it resolves the focused element through
					// FocusManager, while GetNamespaceBasePath routes Windows.UI.ViewManagement stubs
					// into Uno.UWP. The event args and interop types follow that placement.
					return true;

				case "Microsoft.UI.Xaml.Controls.XamlControlsResources":
					// Skipped because the type is placed in the Uno.UI.FluentTheme assembly
					return true;

				case "Windows.Devices.ILowLevelDevicesAggregateProvider":
				case "Windows.Devices.LowLevelDevicesAggregateProvider":
				case "Windows.Devices.LowLevelDevicesController":
				case "Windows.ApplicationModel.Background.PhoneTrigger":
					// Skipped because the type signatures reference types in namespaces
					// excluded via _excludedNamespacePrefixes (Windows.Devices.{Adc,Gpio,
					// I2c,Pwm,Spi}.Provider and Windows.ApplicationModel.Calls.Background),
					// which would cause CS0234 in the generated stubs.
					return true;

				case "Microsoft.UI.Xaml.DependencyObject":
					// On WinUI, DependencyObject has more than we currently want.
					return true;
			}


			return false;
		}

		protected void BuildInterfaceImplementations(INamedTypeSymbol type, IndentedStringBuilder b, PlatformSymbols<INamedTypeSymbol> types, List<IMethodSymbol> writtenMethods)
		{
			if (type.TypeKind != TypeKind.Interface)
			{
				var implementedInterfaces = new HashSet<INamedTypeSymbol>();

				foreach (var iface in type.Interfaces.Where(i => i.DeclaredAccessibility == Accessibility.Public))
				{
					if (
						iface.MetadataName is "Windows.Foundation.IAsyncAction" or "IWinRTObject"
						|| iface.ToDisplayString() == "Windows.Foundation.IStringable"
						|| iface.OriginalDefinition.MetadataName == "Windows.Foundation.Collections.IIterator`1"
						|| iface.OriginalDefinition.MetadataName == "Windows.Foundation.IAsyncOperation`1"
					)
					{
						continue;
					}

					var enumerable = GetAllInterfaces(iface).Distinct(new NamedTypeSymbolStringComparer()).ToArray();

					foreach (var inner in enumerable)
					{
						if (ShouldSkipInterface(inner))
						{
							continue;
						}

						// Skip generating collection interface implementations for types
						// whose base class already provides working implementations.
						if (_skipCollectionInterfaceImplementationTypes.Contains(type.ToString())
							&& IsCollectionInterface(inner))
						{
							b.AppendLineInvariant($"// Processing: {inner}");
							continue;
						}

						if (implementedInterfaces.Add(inner))
						{
							BuildInterfaceImplementation(b, type, inner, types, writtenMethods);
						}
					}
				}
			}
		}

		private IEnumerable<INamedTypeSymbol> GetAllInterfaces(INamedTypeSymbol roslynInterface)
		{
			yield return roslynInterface;

			foreach (var iface in roslynInterface.Interfaces)
			{
				foreach (var inner in GetAllInterfaces(iface))
				{
					yield return inner;
				}
			}
		}

		private void BuildInterfaceImplementation(
			IndentedStringBuilder b,
			INamedTypeSymbol ownerType,
			INamedTypeSymbol ifaceSymbol,
			PlatformSymbols<INamedTypeSymbol> types,
			List<IMethodSymbol> writtenMethods
		)
		{
			b.AppendLineInvariant($"// Processing: {ifaceSymbol}");

			foreach (var method in ifaceSymbol.GetMembers().OfType<IMethodSymbol>())
			{
				var isSpecialType = method.MethodKind == MethodKind.PropertyGet
					|| method.MethodKind == MethodKind.PropertySet
					|| method.MethodKind == MethodKind.EventAdd
					|| method.MethodKind == MethodKind.EventRemove
					|| method.MethodKind == MethodKind.EventRaise
					;
				if (isSpecialType)
				{
					continue;
				}

				var isDefinedInClass = ownerType.GetMembers(method.Name).OfType<IMethodSymbol>().Any(m =>
						m.DeclaredAccessibility == Accessibility.Public
						&& m.Parameters.Select(p => p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)).SequenceEqual(method.Parameters.Select(p2 => p2.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)))
						&& m.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == method.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
					);
				if (isDefinedInClass)
				{
					continue;
				}

				var isAlreadyGenerated = writtenMethods.Any(m => m.Name == method.Name
						&& m.DeclaredAccessibility == Accessibility.Public
						&& m.Parameters.Select(p => p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)).SequenceEqual(method.Parameters.Select(p2 => p2.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)))
						&& m.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == method.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
					);

				if (isAlreadyGenerated || !IsNotWinAppSDKMapping(ownerType, method))
				{
					continue;
				}

				var allMethods = GetAllGetNonGeneratedMembers(types, method.Name, q => q.OfType<IMethodSymbol>().FirstOrDefault());

				if (allMethods.HasUndefined)
				{
					allMethods.AppendIf(b);
					var parms = string.Join(", ", method.Parameters.Select(p => $"{GetParameterRefKind(p)}{TransformType(p.Type)} {SanitizeParameter(p.Name)}"));
					var returnTypeName = TransformType(method.ReturnType);
					var typeAccessibility = GetMethodAccessibility(method);
					var explicitImplementation = typeAccessibility == "" ? $"global::{ifaceSymbol}." : "";

					b.AppendLineInvariant($"// DeclaringType: {ifaceSymbol}");

					b.AppendLineInvariant($"[global::Uno.NotImplemented({allMethods.GenerateNotImplementedList()})]");
					using (b.BlockInvariant($"{typeAccessibility} {returnTypeName} {explicitImplementation}{method.Name}({parms})"))
					{
						b.AppendLineInvariant($"throw new global::System.NotSupportedException();");
					}

					using (b.Indent(-b.CurrentLevel))
					{
						b.AppendLineInvariant($"#endif");
					}
				}
			}

			foreach (var property in ifaceSymbol.GetMembers().OfType<IPropertySymbol>())
			{
				var propertyTypeName = TransformType(property.Type);
				var parms = string.Join(", ", property.GetMethod?.Parameters.Select(p => $"{TransformType(p.Type)} {SanitizeParameter(p.Name)}") ?? Array.Empty<string>());
				var allProperties = GetAllMatchingPropertyMember(types, property);

				if (ownerType.GetMembers(property.Name).OfType<IPropertySymbol>().Any(p =>
					   p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == property.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
					)
					|| !IsNotWinAppSDKMapping(ownerType, property))
				{
					continue;
				}

				if (ownerType.FindImplementationForInterfaceMember(property) is IPropertySymbol { ExplicitInterfaceImplementations.Length: > 0 })
				{
					// The explicit interface implementation will be generated while generating other members of ownerType.
					// We shouldn't generate an implicit implementation.
					continue;
				}

				if (allProperties.HasUndefined)
				{
					allProperties.AppendIf(b);

					var v = property.IsIndexer ? $"public {propertyTypeName} this[{parms}]" : $"public {propertyTypeName} {property.Name}";

					b.AppendLineInvariant($"[global::Uno.NotImplemented({allProperties.GenerateNotImplementedList()})]");
					using (b.BlockInvariant(v))
					{
						if (property.GetMethod != null)
						{
							using (b.BlockInvariant($"get"))
							{
								b.AppendLineInvariant($"throw new global::System.NotSupportedException();");
							}
						}
						if (property.SetMethod != null)
						{
							using (b.BlockInvariant($"set"))
							{
								b.AppendLineInvariant($"throw new global::System.NotSupportedException();");
							}
						}
					}

					using (b.Indent(-b.CurrentLevel))
					{
						b.AppendLineInvariant($"#endif");
					}
				}
				else
				{
					b.AppendLineInvariant($"// Skipping already implement {property}");
				}
			}
		}

		private IPropertySymbol GetMatchingPropertyMember(INamedTypeSymbol androidType, IPropertySymbol property)
		{
			return GetNonGeneratedMembers(androidType, property.Name)
								.OfType<IPropertySymbol>()
								.Where(prop => prop.Parameters.Select(p => p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)).SequenceEqual(property.Parameters.Select(p => p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))) && prop.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == property.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))
								.FirstOrDefault();
		}

		private string GetMethodAccessibility(IMethodSymbol method)
		{
			if (
				method.ContainingType.ToString() == "System.Collections.IEnumerable"
				&& method.Name == "GetEnumerator"
			)
			{
				return "";
			}
			else
			{
				return "public";
			}
		}

		private string TransformType(ITypeSymbol typeSymbol)
		{
			var originalTypeSymbol = typeSymbol;

			if (typeSymbol is INamedTypeSymbol namedType)
			{
				return namedType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
			}

			if (typeSymbol is IArrayTypeSymbol arrayTypeSymbol)
			{
				return arrayTypeSymbol.ElementType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + "[]";
			}

			return typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
		}

		private static bool IsCollectionInterface(INamedTypeSymbol iface)
		{
			var name = iface.OriginalDefinition.ToDisplayString();
			return name is
				"System.Collections.Generic.IList<T>" or
				"System.Collections.Generic.ICollection<T>" or
				"System.Collections.Generic.IEnumerable<T>" or
				"System.Collections.IEnumerable";
		}

		/// <summary>
		/// Checks if a member (method or property) is an implementation of a collection
		/// interface member (IList&lt;T&gt;, ICollection&lt;T&gt;, IEnumerable&lt;T&gt;, IEnumerable).
		/// Used to skip generating NotImplemented stubs for members that are already
		/// provided by the DependencyObjectCollection&lt;T&gt; base class.
		/// </summary>
		private static bool IsCollectionInterfaceMember(ISymbol member, INamedTypeSymbol containingType)
		{
			foreach (var iface in containingType.AllInterfaces)
			{
				if (!IsCollectionInterface(iface))
				{
					continue;
				}

				foreach (var ifaceMember in iface.GetMembers())
				{
					if (ifaceMember.Kind != member.Kind)
					{
						continue;
					}

					var impl = containingType.FindImplementationForInterfaceMember(ifaceMember);
					if (impl != null && SymbolEqualityComparer.Default.Equals(impl, member))
					{
						return true;
					}

					// CsWinRT projections may use explicit interface implementations for
					// collection members (e.g., IList<T>.this[int]) while also exposing a
					// public member with the same signature. FindImplementationForInterfaceMember
					// returns the explicit implementation, which won't equal the public member.
					// Fall back to name+kind matching for indexers and common collection members.
					if (member is IPropertySymbol memberProp && ifaceMember is IPropertySymbol ifaceProp
						&& memberProp.IsIndexer && ifaceProp.IsIndexer)
					{
						return true;
					}

					if (member is IMethodSymbol memberMethod && ifaceMember is IMethodSymbol ifaceMethod
						&& memberMethod.Name == ifaceMethod.Name
						&& memberMethod.Parameters.Length == ifaceMethod.Parameters.Length)
					{
						return true;
					}
				}
			}

			return false;
		}

		private static bool ShouldSkipInterface(INamedTypeSymbol iface)
		{
			// IEquatable<T> on WinRT classes is CsWinRT COM-identity plumbing (struct equality is handled by
			// IsSelfEquatableStructInterface). The others are WinRT projection infrastructure, not part of the API.
			return iface.Name is "IEquatable" or "IDynamicInterfaceCastable" or "ICustomQueryInterface" or "IUnmanagedVirtualMethodTableProvider";
		}

		// IEquatable<T> on a WinRT struct is backed by the memberwise members from BuildStructEquality.
		private static bool IsSelfEquatableStructInterface(INamedTypeSymbol type, INamedTypeSymbol iface)
			=> HasProjectedStructEquality(type)
				&& iface is { Name: "IEquatable", TypeArguments.Length: 1 }
				&& SymbolEqualityComparer.Default.Equals(iface.TypeArguments[0], type);

		// A struct CsWinRT doesn't generate (WinUI hand-writes it over private fields), so BuildStructEquality skips it.
		private static bool IsHandProjectedStruct(INamedTypeSymbol type)
			=> type.TypeKind == TypeKind.Struct
				&& !type.GetMembers().OfType<IFieldSymbol>().Any(f => !f.IsStatic && f.DeclaredAccessibility == Accessibility.Public);

		private static bool HasProjectedStructEquality(INamedTypeSymbol type)
			=> type.TypeKind == TypeKind.Struct && !type.GetMembers(WellKnownMemberNames.EqualityOperatorName).IsEmpty;

		/// <summary>
		/// Emits the memberwise equality members CsWinRT projects on WinRT structs (see write_struct in
		/// CsWinRT's code_writers.h), for each platform whose hand-written partial doesn't declare them.
		/// </summary>
		protected void BuildStructEquality(INamedTypeSymbol type, IndentedStringBuilder b, PlatformSymbols<INamedTypeSymbol> types)
		{
			if (!HasProjectedStructEquality(type))
			{
				return;
			}

			var fields = type.GetMembers().OfType<IFieldSymbol>().Where(f => !f.IsStatic && f.DeclaredAccessibility == Accessibility.Public).ToArray();
			if (fields.Length == 0)
			{
				return;
			}

			// Same semantics as CsWinRT, but each member compares fields itself instead of delegating (Equals => ==):
			// a hand-written partial may implement == via Equals, and delegating back would recurse forever.
			var name = type.Name;
			string FieldsEqual(string x, string y, string indent = "\t")
				=> string.Join($"\n{indent}&& ", fields.Select(f => $"{x}{f.Name} == {y}{f.Name}"));
			var fieldsHash = string.Join("\n\t^ ", fields.Select(f => $"{f.Name}.GetHashCode()"));

			foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
			{
				var code = method switch
				{
					{ Name: WellKnownMemberNames.EqualityOperatorName } => $"public static bool operator ==({name} x, {name} y)\n\t=> {FieldsEqual("x.", "y.")};",
					{ Name: WellKnownMemberNames.InequalityOperatorName } => $"public static bool operator !=({name} x, {name} y)\n\t=> !({FieldsEqual("x.", "y.", "\t\t")});",
					{ Name: "Equals", Parameters: [{ Type.SpecialType: SpecialType.System_Object }] } => $"public override bool Equals(object obj)\n\t=> obj is {name} that\n\t&& {FieldsEqual("", "that.")};",
					{ Name: "Equals", Parameters.Length: 1 } => $"public bool Equals({name} other)\n\t=> {FieldsEqual("", "other.")};",
					{ Name: "GetHashCode", Parameters.IsEmpty: true } => $"public override int GetHashCode()\n\t=> {fieldsHash};",
					_ => null,
				};

				if (code is null)
				{
					continue;
				}

				var declared = new PlatformSymbols<IMethodSymbol>(
					androidType: FindDeclaredMethod(types.AndroidSymbol, method),
					iOSType: FindDeclaredMethod(types.IOSSymbol, method),
					tvOSType: FindDeclaredMethod(types.TvOSSymbol, method),
					netStdRerefenceType: FindDeclaredMethod(types.NetStdReferenceSymbol, method),
					wasmType: FindDeclaredMethod(types.WasmSymbol, method),
					skiaType: FindDeclaredMethod(types.SkiaSymbol, method),
					uapType: method,
					emitNonSkiaDefines: CurrentTypeEmitsNonSkiaDefines
				);

				if (declared.HasUndefined)
				{
					declared.AppendIf(b);
					foreach (var line in code.Split('\n'))
					{
						b.AppendLineInvariant("{0}", line);
					}
					using (b.Indent(-b.CurrentLevel))
					{
						b.AppendLineInvariant("#endif");
					}
				}
				else
				{
					b.AppendLineInvariant($"// Skipping already declared method {method}");
				}
			}
		}

		// Unlike FindMatchingMethod, ignores inherited members (ValueType.Equals/GetHashCode) and modifier differences.
		private static IMethodSymbol FindDeclaredMethod(INamedTypeSymbol unoType, IMethodSymbol uapMethod)
			=> unoType?
				.GetMembers(uapMethod.Name)
				.OfType<IMethodSymbol>()
				.FirstOrDefault(m =>
					m.Locations.None(l => PlatformSymbols<IMethodSymbol>.IsGeneratedFile(l.SourceTree?.FilePath ?? ""))
					&& m.Parameters.Length == uapMethod.Parameters.Length
					&& m.Parameters.Zip(uapMethod.Parameters).All(p =>
						p.First.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == p.Second.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));

		protected string BuildInterfaces(INamedTypeSymbol type)
		{
			var ifaces = new List<string>();

			if (HasValidBaseType(type))
			{
				ifaces.Add($"{SanitizeType(type.BaseType)}");
			}

			foreach (var iface in type.Interfaces)
			{
				if (ShouldSkipInterface(iface) && !IsSelfEquatableStructInterface(type, iface))
				{
					continue;
				}
				if (iface.DeclaredAccessibility == Accessibility.Public
					&& iface.MetadataName != "Windows.Foundation.IStringable"
					&& iface.MetadataName != "IWinRTObject")
				{
					ifaces.Add(MapWinAppSDKTypes(SanitizeType(iface)));
				}
			}

			if (ifaces.Any())
			{
				return $" : {string.Join(", ", ifaces)}";
			}

			return "";
		}

		private static bool HasValidBaseType(INamedTypeSymbol type)
			=> type.BaseType is { } baseType && baseType.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType or SpecialType.System_Enum) &&
				!_skipBaseTypes.Contains(type.ToString());

		protected void BuildDelegate(INamedTypeSymbol type, IndentedStringBuilder b, PlatformSymbols<INamedTypeSymbol> types)
		{
			if (types.HasUndefined)
			{
				types.AppendIf(b);

				var IMethodSymbol = type.GetMembers("Invoke").OfType<IMethodSymbol>().First();
				var members = string.Join(", ", IMethodSymbol.Parameters.Select(p => $"{SanitizeType(p.Type)} {SanitizeParameter(p.Name)}"));

				b.AppendLineInvariant($"public delegate {SanitizeType(IMethodSymbol.ReturnType)} {type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}({members});");

				using (b.Indent(-b.CurrentLevel))
				{
					b.AppendLineInvariant($"#endif");
				}
			}
			else
			{
				b.AppendLineInvariant($"// Skipping already declared delegate {type}");
			}
		}

		/// <summary>
		/// Returns true if any platform has the enum type hand-written (non-generated)
		/// but is missing a field with the given name.
		/// </summary>
		private static bool IsEnumFieldMissingOnHandWrittenPlatform(PlatformSymbols<INamedTypeSymbol> typeSymbols, string fieldName)
		{
			return IsMissingOnPlatform(typeSymbols.AndroidSymbol)
				|| IsMissingOnPlatform(typeSymbols.IOSSymbol)
				|| IsMissingOnPlatform(typeSymbols.TvOSSymbol)
				|| IsMissingOnPlatform(typeSymbols.WasmSymbol)
				|| IsMissingOnPlatform(typeSymbols.SkiaSymbol)
				|| IsMissingOnPlatform(typeSymbols.NetStdReferenceSymbol);

			bool IsMissingOnPlatform(INamedTypeSymbol typeOnPlatform)
			{
				if (typeOnPlatform is null)
				{
					return false; // Type doesn't exist on this platform at all
				}

				// Check if the type is hand-written (non-generated)
				var isHandWritten = !typeOnPlatform.DeclaringSyntaxReferences
					.All(r => PlatformSymbols<ISymbol>.IsGeneratedFile(r.SyntaxTree.FilePath));

				if (!isHandWritten)
				{
					return false; // Generated enum will include the field
				}

				// Check if the field exists by name
				return !typeOnPlatform.GetMembers(fieldName).Any();
			}
		}

		/// <summary>
		/// Checks if any platform has a hand-written enum with a different underlying type than WinUI.
		/// </summary>
		private static string CheckEnumUnderlyingTypeMismatch(INamedTypeSymbol uapType, PlatformSymbols<INamedTypeSymbol> typeSymbols)
		{
			var expected = uapType.EnumUnderlyingType;
			if (expected is null)
			{
				return null;
			}

			return CheckPlatform(typeSymbols.AndroidSymbol, "Android")
				?? CheckPlatform(typeSymbols.IOSSymbol, "iOS")
				?? CheckPlatform(typeSymbols.TvOSSymbol, "tvOS")
				?? CheckPlatform(typeSymbols.WasmSymbol, "WASM")
				?? CheckPlatform(typeSymbols.SkiaSymbol, "Skia")
				?? CheckPlatform(typeSymbols.NetStdReferenceSymbol, "NetStdReference");

			string CheckPlatform(INamedTypeSymbol platformType, string platformName)
			{
				if (platformType is null)
				{
					return null;
				}

				var isHandWritten = !platformType.DeclaringSyntaxReferences
					.All(r => PlatformSymbols<ISymbol>.IsGeneratedFile(r.SyntaxTree.FilePath));

				if (!isHandWritten)
				{
					return null;
				}

				if (platformType.EnumUnderlyingType is not null
					&& platformType.EnumUnderlyingType.SpecialType != expected.SpecialType)
				{
					return $"underlying type is {platformType.EnumUnderlyingType.ToDisplayString()} but WinUI defines it as {expected.ToDisplayString()}";
				}

				return null;
			}
		}

		protected void BuildFields(INamedTypeSymbol type, IndentedStringBuilder b, PlatformSymbols<INamedTypeSymbol> types)
		{
			var enumErrors = new List<string>();

			if (type.TypeKind == TypeKind.Enum)
			{
				var underlyingTypeMismatch = CheckEnumUnderlyingTypeMismatch(type, types);
				if (underlyingTypeMismatch != null)
				{
					enumErrors.Add(underlyingTypeMismatch);
				}
			}

			foreach (var field in type.GetMembers().OfType<IFieldSymbol>())
			{
				if (field.DeclaredAccessibility == Accessibility.Private)
				{
					continue;
				}

				// These are public on WinUI.
				// TODO: Verify whether we want to match the API surface for a bad public API like this.
				if (type.Name == "Point" && field.Name is "_x" or "_y")
				{
					continue;
				}

				if (type.Name == "Rect" && field.Name is "_x" or "_y" or "_width" or "_height")
				{
					continue;
				}

				if (type.Name == "Size" && field.Name is "_width" or "_height")
				{
					continue;
				}

				var allmembers = GetAllGetNonGeneratedMembers(types, field.Name, q => q.FirstOrDefault(f => SymbolMatchingHelpers.AreMatching(field, f)), field);

				if (allmembers.HasUndefined)
				{
					allmembers.AppendIf(b);

					var staticQualifier = field.IsStatic ? "static " : "";

					if (type.TypeKind == TypeKind.Enum)
					{
						var constantValue = field.ConstantValue != null ? $" = {field.ConstantValue}" : string.Empty;

						b.AppendLineInvariant($"{field.Name}{constantValue},");

						// Check if any platform has the enum hand-written but is missing this field.
						// Platforms using the generated enum will get the field from generated code.
						if (IsEnumFieldMissingOnHandWrittenPlatform(types, field.Name))
						{
							enumErrors.Add($"missing member {field.Name} (= {field.ConstantValue})");
						}
					}
					else
					{
						b.AppendLineInvariant($"public {staticQualifier}{SanitizeType(field.Type)} {field.Name};");
					}

					using (b.Indent(-b.CurrentLevel))
					{
						b.AppendLineInvariant($"#endif");
					}
				}
				else
				{
					b.AppendLineInvariant($"// Skipping already declared field {field}");

					// For already-declared enum fields, verify the value matches WinUI.
					// Value mismatches are always an error regardless of how many platforms have hand-written code.
					if (type.TypeKind == TypeKind.Enum && field.HasConstantValue)
					{
						var existingField = allmembers.AndroidSymbol ?? allmembers.IOSSymbol ?? allmembers.SkiaSymbol
							?? allmembers.WasmSymbol ?? allmembers.NetStdReferenceSymbol;

						if (existingField is IFieldSymbol existingEnumField
							&& existingEnumField.HasConstantValue
							&& !Equals(field.ConstantValue, existingEnumField.ConstantValue))
						{
							enumErrors.Add($"{field.Name} has value {existingEnumField.ConstantValue} but WinUI defines it as {field.ConstantValue}");
						}
					}
				}
			}

			if (type.TypeKind == TypeKind.Enum && enumErrors.Count > 0)
			{
				MissingEnumMembers = enumErrors;
			}
		}

		/// <summary>
		/// Reports hand-written overrides whose return or property type differs from the overridden member (C# covariant returns).
		/// WinUI members are only visited on the type that declares them, so such an override would otherwise go unnoticed,
		/// while WinRT has no covariant returns and any further override with the WinUI signature fails with CS0508.
		/// </summary>
		protected void BuildOverrideTypeMismatchErrors(IndentedStringBuilder b, PlatformSymbols<INamedTypeSymbol> types)
		{
			var errors = new[] { types.AndroidSymbol, types.IOSSymbol, types.TvOSSymbol, types.NetStdReferenceSymbol, types.WasmSymbol, types.SkiaSymbol }
				.Where(t => t is not null)
				.SelectMany(t => t.GetMembers())
				.Where(m => m.IsOverride
					&& m.DeclaredAccessibility is Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal
					&& m.Locations.All(l => l.SourceTree is { } tree && !PlatformSymbols<ISymbol>.IsGeneratedFile(tree.FilePath)))
				.Select(GetOverrideTypeMismatch)
				.Where(e => e is not null)
				.Distinct()
				.ToList();

			foreach (var error in errors)
			{
				using (b.Indent(-b.CurrentLevel))
				{
					b.AppendLineInvariant($"#error {error}. Update the hand-written source file to match WinUI.");
				}
			}

			static string GetOverrideTypeMismatch(ISymbol member)
			{
				var (type, overriddenType, overridden) = member switch
				{
					IMethodSymbol { MethodKind: MethodKind.Ordinary, OverriddenMethod: { } o } m => (m.ReturnType, o.ReturnType, (ISymbol)o),
					IPropertySymbol { OverriddenProperty: { } o } p => (p.Type, o.Type, o),
					_ => default,
				};

				if (overridden is null || SymbolEqualityComparer.Default.Equals(type, overriddenType))
				{
					return null;
				}

				return $"{member.ToDisplayString()} returns {type.ToDisplayString()} but overrides {overridden.ToDisplayString()} which returns {overriddenType.ToDisplayString()}";
			}
		}

		protected void BuildEvents(INamedTypeSymbol type, IndentedStringBuilder b, PlatformSymbols<INamedTypeSymbol> types)
		{
			foreach (var eventMember in type.GetMembers().OfType<IEventSymbol>())
			{
				if (!IsNotWinAppSDKMapping(type, eventMember))
				{
					continue;
				}

				var allMembers = GetAllMatchingEvents(types, eventMember);

				if (allMembers.HasUndefined)
				{
					allMembers.AppendIf(b);

					var staticQualifier = eventMember.AddMethod.IsStatic ? "static " : "";

					if (type.TypeKind == TypeKind.Interface)
					{
						b.AppendLineInvariant($"{staticQualifier}event {MapWinAppSDKTypes(SanitizeType(eventMember.Type))} {eventMember.Name};");
					}
					else
					{
						var notImplementedList = allMembers.GenerateNotImplementedList();
						b.AppendLineInvariant($"[global::Uno.NotImplemented({notImplementedList})]");

						string accessModifier;
						string eventName;
						if (eventMember.ExplicitInterfaceImplementations.IsEmpty)
						{
							eventName = eventMember.Name;
							accessModifier = "public ";
						}
						else
						{
							var explicitImpl = eventMember.ExplicitInterfaceImplementations.Single();
							var interfaceSymbol = (INamedTypeSymbol)explicitImpl.ContainingSymbol;
							eventName = $"{MapWinAppSDKTypes(SanitizeType(interfaceSymbol))}.{explicitImpl.Name}";
							accessModifier = string.Empty;
						}

						string declaration = $"{accessModifier}{staticQualifier}event {MapWinAppSDKTypes(SanitizeType(eventMember.Type))} {eventName}";

						using (b.BlockInvariant(declaration))
						{
							b.AppendLineInvariant($"[global::Uno.NotImplemented({notImplementedList})]");
							using (b.BlockInvariant($"add"))
							{
								BuildNotImplementedException(b, eventMember, false);
							}
							b.AppendLineInvariant($"[global::Uno.NotImplemented({notImplementedList})]");
							using (b.BlockInvariant($"remove"))
							{
								BuildNotImplementedException(b, eventMember, false);
							}
						}
					}

					using (b.Indent(-b.CurrentLevel))
					{
						b.AppendLineInvariant($"#endif");
					}
				}
				else
				{
					b.AppendLineInvariant($"// Skipping already declared event {eventMember}");
				}
			}
		}

		private void BuildNotImplementedException(IndentedStringBuilder b, ISymbol member, bool forceRaise)
		{
			var typeName = member.ContainingType.ToDisplayString();
			var memberName = member.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat
				.RemoveMemberOptions(SymbolDisplayMemberOptions.IncludeContainingType | SymbolDisplayMemberOptions.IncludeType));

			if (forceRaise)
			{
				b.AppendLineInvariant(
					$"throw global::Windows.Foundation.Metadata.ApiInformation.CreateNotImplementedException(\"{typeName}\", \"{memberName}\");"
				);
			}
			else
			{
				b.AppendLineInvariant(
					$"global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented(\"{typeName}\", \"{memberName}\");"
				);
			}
		}

		protected void BuildMethods(INamedTypeSymbol type, IndentedStringBuilder b, PlatformSymbols<INamedTypeSymbol> types, List<IMethodSymbol> writtenMethods)
		{
			foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
			{
				var methods = GetAllMatchingMethods(types, method);

				var parameters = string.Join(", ", method.Parameters.Select(p => $"{GetParameterRefKind(p)}{SanitizeType(p.Type)} {SanitizeParameter(p.Name)}"));
				var staticQualifier = method.IsStatic ? "static " : "";
				var overrideQualifier = method is { Name: "ToString" or "GetHashCode", Parameters.IsEmpty: true } || method.IsOverride ? "override " : "";
				var virtualQualifier = method.IsVirtual ? "virtual " : "";
				var visiblity = method.DeclaredAccessibility.ToString().ToLowerInvariant();

				if (
					method.MethodKind == MethodKind.Constructor
					&& type.TypeKind != TypeKind.Interface
					&& !SkipMethod(type, method)
					&& type.Name != "DependencyObject"
					&& (
						!type.IsValueType
						|| (type.IsValueType && method.Parameters.Length != 0)
					)
				)
				{
					if (methods.HasUndefined)
					{
						methods.AppendIf(b);

						// Find the best matching base constructor:
						// 1. Prefer constructors whose parameters match (as a prefix) over parameterless fallback
						// 2. Among matching constructors, prefer the one with the most parameters
						var q = from ctor in type.BaseType?.GetMembers().OfType<IMethodSymbol>()
								where ctor.MethodKind == MethodKind.Constructor
								where ctor.Parameters.Length == 0 // Parameterless always qualifies as fallback.
								|| (ctor.Parameters.Length <= method.Parameters.Length
									&& ctor
										.Parameters
										.Select(p => p.Type)
										.SequenceEqual(
											method
												.Parameters
												.Take(ctor.Parameters.Length)
												.Select(p => p.Type)
												, InheritanceTypeComparer.Instance
										))
								orderby ctor.Parameters.Length descending
								select ctor;

						var baseParamString = string.Join(", ", q.FirstOrDefault()?.Parameters.Select(p => p.Name) ?? Array.Empty<string>());

						var baseParams = type.TypeKind != TypeKind.Struct && type.BaseType?.SpecialType != SpecialType.System_Object && q.Any() ? $" : base({baseParamString})" : "";

						b.AppendLineInvariant($"[global::Uno.NotImplemented({methods.GenerateNotImplementedList()})]");
						using (b.BlockInvariant($"{visiblity} {type.Name}({parameters}){baseParams}"))
						{
							BuildNotImplementedException(b, method, false);
						}

						using (b.Indent(-b.CurrentLevel))
						{
							b.AppendLineInvariant($"#endif");
						}

						writtenMethods.Add(method);
					}
					else
					{
						b.AppendLineInvariant($"// Skipping already declared method {method}");
					}
				}

				if (
						(method.MethodKind == MethodKind.Ordinary || (method.MethodKind is MethodKind.UserDefinedOperator or MethodKind.Conversion && IsHandProjectedStruct(type)))
						&& !SkipMethod(type, method)
						&& IsNotWinAppSDKMapping(type, method)
						&& (
							method.DeclaredAccessibility == Accessibility.Public
							|| method.DeclaredAccessibility == Accessibility.Protected
						)
					)
				{
					if (methods.HasUndefined)
					{
						// Skip generating stubs for collection methods on types whose
						// base class (DependencyObjectCollection<T>) already provides
						// working implementations. The generator's FindMatchingMethod
						// fails to match inherited generic methods.
						if (_skipCollectionInterfaceImplementationTypes.Contains(type.ToString())
							&& IsCollectionInterfaceMember(method, type))
						{
							b.AppendLineInvariant($"// Skipping collection method provided by base class: {method}");
							continue;
						}

						methods.AppendIf(b);
						string genericParameters = string.Empty;
						if (method.TypeParameters.Length > 0)
						{
							genericParameters = $"<{string.Join(", ", method.TypeParameters.Select(p => p.Name))}>";
						}

						var declaration = method.MethodKind switch
						{
							MethodKind.UserDefinedOperator => $"{SanitizeType(method.ReturnType)} operator {SyntaxFacts.GetText(SyntaxFacts.GetOperatorKind(method.Name))}({parameters})",
							MethodKind.Conversion => $"{(method.Name == WellKnownMemberNames.ImplicitConversionName ? "implicit" : "explicit")} operator {SanitizeType(method.ReturnType)}({parameters})",
							_ => $"{SanitizeType(method.ReturnType)} {method.Name}{genericParameters}({parameters})",
						};

						if (type.TypeKind == TypeKind.Interface || type.Name == "DependencyObject")
						{
							b.AppendLineInvariant($"{declaration};");
						}
						else
						{
							b.AppendLineInvariant($"[global::Uno.NotImplemented({methods.GenerateNotImplementedList()})]");
							using (b.BlockInvariant($"{visiblity} {staticQualifier}{overrideQualifier}{virtualQualifier}{declaration}"))
							{
								var filteredName = method.Name.TrimStart("Get", StringComparison.Ordinal).TrimStart("Set", StringComparison.Ordinal);
								var isAttachedPropertyMethod =
									(method.Name.StartsWith("Get", StringComparison.Ordinal) || method.Name.StartsWith("Set", StringComparison.Ordinal))
									&& method.IsStatic
									&& type
										.GetMembers(filteredName + "Property")
										.OfType<IPropertySymbol>()
										.Where(f => SymbolEqualityComparer.Default.Equals(f.Type, _dependencyPropertySymbol))
										.Any();

								if (isAttachedPropertyMethod)
								{
									var instanceParamName = SanitizeParameter(method.Parameters[0].Name);

									if (method.Name.StartsWith("Get", StringComparison.Ordinal))
									{
										b.AppendLineInvariant($"return ({SanitizeType(method.ReturnType)}){instanceParamName}.GetValue({filteredName}Property);");

									}
									else if (method.Name.StartsWith("Set", StringComparison.Ordinal))
									{
										var valueParameter = method.Parameters[1];
										var valueParamName = SanitizeParameter(valueParameter.Name);
										if (valueParameter.Type.SpecialType is SpecialType.System_Int32 or SpecialType.System_Double or SpecialType.System_Boolean)
										{
											valueParamName = $"global::Uno.UI.Helpers.Boxes.Boxer.Box({valueParamName})";
										}

										b.AppendLineInvariant($"{instanceParamName}.SetValue({filteredName}Property, {valueParamName});");
									}
								}
								else
								{
									bool hasReturnValue =
										method.ReturnType.SpecialType != SpecialType.System_Void
										|| method.Parameters.Any(p => p.RefKind == RefKind.Out);

									BuildNotImplementedException(b, method, hasReturnValue);
								}
							}
						}

						using (b.Indent(-b.CurrentLevel))
						{
							b.AppendLineInvariant($"#endif");
						}

						writtenMethods.Add(method);
					}
					else
					{
						b.AppendLineInvariant($"// Skipping already declared method {method}");
					}
				}
				else if (!IsWinRTInfrastructureMember(method))
				{
					b.AppendLineInvariant($"// Forced skipping of method {method}");
				}
			}
		}

		private bool SkipMethod(INamedTypeSymbol type, IMethodSymbol method)
		{
			if (method.ContainingType.Name == "SwapChainPanel")
			{
				switch (method.Name)
				{
					// This member uses the experimental input layer from UWP
					case "CreateCoreIndependentInputSource":
						return true;
				}
			}

			if (method.ContainingType.Name == "VisualInteractionSource")
			{
				switch (method.Name)
				{
					// This member uses the experimental input layer from UWP
					case "TryRedirectForManipulation":
						return true;
				}
			}

			if (method.ContainingType.Name == "UIElement")
			{
				switch (method.Name)
				{
					// This member uses the experimental input layer from UWP
					case "StartDragAsync":
						return true;
				}
			}

			if (method.Name is "FromAbi" or "IsOverridableInterface" or "IsInterfaceImplemented" or "GetInterfaceImplementation" or "GetInterface")
			{
				return true;
			}

			// On runtime classes these are CsWinRT COM-identity plumbing; on hand-projected structs they are real API.
			if (method.Name is "GetHashCode" or "Equals" && !IsHandProjectedStruct(type))
			{
				return true;
			}

			if (method.Name == "As" && method.TypeParameters.Length == 1 && method.TypeParameters[0].Name == "I")
			{
				return true;
			}

			if (method.MethodKind == MethodKind.Constructor && method.Parameters.Length == 1 &&
				method.Parameters[0].Type.Name is "IObjectReference" or "DerivedComposed")
			{
				return true;
			}

			if (method.ContainingType.Name == "GraphicsCaptureItem")
			{
				switch (method.Name)
				{
					// Will not be implemented in the UWP API set
					case "CreateFromVisual":
						return true;
				}
			}

			if (method.ContainingType.Name == "MediaPlayer")
			{
				switch (method.Name)
				{
					// Will not be implemented in the UWP API set
					case "GetSurface":
						return true;
				}
			}

			if (method.ContainingType.Name == "PalmRejectionDelayZonePreview")
			{
				switch (method.Name)
				{
					// Will not be implemented in the UWP API set
					case "CreateForVisual":
						return true;
				}
			}

			if (method.ContainingType.Name == "ScrollControllerInteractionRequestedEventArgs"
				&& method.MethodKind == MethodKind.Constructor
				&& method.Parameters.Length == 1
				&& method.Parameters[0].Type.ToDisplayString() == "Microsoft.UI.Input.Experimental.ExpPointerPoint")
			{
				// This member uses the experimental input layer from UWP
				return true;
			}

			return false;
		}

		/// <summary>
		/// Identifies WinRT CsWinRT projection infrastructure members that should be
		/// silently skipped without emitting "Forced skipping" comments.
		/// </summary>
		private static bool IsWinRTInfrastructureMember(IMethodSymbol method)
		{
			// WinRT projection method names
			if (method.Name is "FromAbi" or "IsOverridableInterface" or "IsInterfaceImplemented"
				or "GetInterfaceImplementation" or "GetHashCode" or "Equals")
			{
				return true;
			}

			// Generic As<I>() method
			if (method.Name == "As" && method.TypeParameters.Length == 1
				&& method.TypeParameters[0].Name == "I")
			{
				return true;
			}

			// CsWinRT-generated equality/comparison operators (operator ==, operator !=)
			if (method.MethodKind == MethodKind.UserDefinedOperator)
			{
				return true;
			}

			// WinRT interop constructors (IObjectReference, DerivedComposed)
			if (method.MethodKind == MethodKind.Constructor
				&& method.Parameters.Length == 1
				&& method.Parameters[0].Type.Name is "IObjectReference" or "DerivedComposed")
			{
				return true;
			}

			// Explicit interface implementations of WinRT/interop infrastructure interfaces
			// (e.g., ICustomQueryInterface.GetInterface, IWinRTObject property accessors)
			if (!method.ExplicitInterfaceImplementations.IsEmpty
				&& method.ExplicitInterfaceImplementations.All(
					m => m.ContainingType.Name is "IWinRTObject" or "ICustomQueryInterface"
						|| m.ContainingType.DeclaredAccessibility != Accessibility.Public))
			{
				return true;
			}

			return false;
		}

		private static string GetAccessModifier(IPropertySymbol property)
			=> property.DeclaredAccessibility is Accessibility.Protected or Accessibility.ProtectedOrInternal ? "protected " : "public ";

		private static string GetParameterRefKind(IParameterSymbol p)
			=> p.RefKind != RefKind.None ? $"{p.RefKind.ToString().ToLowerInvariant()} " : "";

		private bool IsNotWinAppSDKMapping(INamedTypeSymbol type, IEventSymbol eventMember)
		{
			foreach (var iface in type.Interfaces.SelectMany(GetAllInterfaces))
			{
				var winAppSDKInterface = GetWinAppSDKInterface(iface);

				if (winAppSDKInterface != null)
				{
					if (
							winAppSDKInterface == BaseXamlNamespace + ".Input.ICommand"
							&& eventMember.Name == "CanExecuteChanged"
						)
					{
						return false;
					}
				}
			}

			return true;
		}

		private bool IsNotWinAppSDKMapping(INamedTypeSymbol type, IMethodSymbol method)
		{
			foreach (var iface in type.Interfaces.SelectMany(GetAllInterfaces))
			{
				var winAppSDKInterface = GetWinAppSDKInterface(iface);

				if (winAppSDKInterface != null)
				{
					if (
						(
							winAppSDKInterface == "Windows.Foundation.Collections.IMap`2"
							&& (
								method.Name == "Clear"
								|| (method.Name == "Remove" && method.ReturnType.Name == "Boolean")
							)
						)
						||
						(
							winAppSDKInterface == "Windows.Foundation.Collections.IVector`1"
							&& method.Name == "Clear"
						)
					)
					{
						return true;
					}
					else if (
							winAppSDKInterface == "Windows.Foundation.Collections.IVectorView`1"
							&& method.Name == "Item"
						)
					{
						return false;
					}
					else
					{
						var type2 = s_referenceCompilation.GetTypeByMetadataName(winAppSDKInterface);

						if (type2 == null)
						{
							// Type not found in reference compilation, continue checking other interfaces
							continue;
						}

						INamedTypeSymbol build()
						{
							if (iface.TypeArguments.Length != 0)
							{
								return type2.Construct(iface.TypeArguments.ToArray());
							}

							return type2;
						}

						var t3 = build();

						var q = from sourceMethod in t3.GetMembers(method.Name).OfType<IMethodSymbol>()
								where sourceMethod.Parameters.Select(p => p.Type.ToDisplayString()).SequenceEqual(method.Parameters.Select(p => p.Type.ToDisplayString()))
								select sourceMethod;

						if (q.Any())
						{
							return false;
						}
					}
				}
			}

			return true;
		}

		private bool IsNotWinAppSDKMapping(INamedTypeSymbol type, IPropertySymbol property)
		{
			try
			{
				foreach (var iface in type.Interfaces.SelectMany(GetAllInterfaces))
				{
					var winAppSDKInterface = GetWinAppSDKInterface(iface);

					if (winAppSDKInterface != null)
					{
						var type2 = s_referenceCompilation.GetTypeByMetadataName(winAppSDKInterface);

						var t3 = type2.Construct(iface.TypeArguments.ToArray());

						var q = from sourceProperty in t3.GetMembers(property.Name).OfType<IPropertySymbol>()
								where SymbolEqualityComparer.Default.Equals(sourceProperty.Type, property.Type)
								select sourceProperty;

						if (q.Any())
						{
							return false;
						}
					}
				}

				return true;
			}
			catch (Exception e)
			{
				_ = e;
				return true;
			}
		}

		private string GetWinAppSDKInterface(INamedTypeSymbol iface)
		{
			switch (iface.ConstructedFrom.ToDisplayString())
			{
				case "System.Collections.Generic.IEnumerable<T>":
					return "Windows.Foundation.Collections.IIterable`1";
				case "System.Threading.Tasks.Task":
					return "Windows.Foundation.IAsyncOperation";
				case "System.Collections.Generic.IReadOnlyDictionary":
					return "Windows.Foundation.Collections.IMapView";
				case "System.Collections.Generic.IDictionary<TKey, TValue>":
					return "Windows.Foundation.Collections.IMap`2";
				case "System.Collections.Generic.IReadOnlyList<T>":
					return "Windows.Foundation.Collections.IVectorView`1";
				case "System.Collections.Generic.IList<T>":
					return "Windows.Foundation.Collections.IVector`1";
				case "System.Collections.Generic.KeyValuePair":
					return "Windows.Foundation.Collections.IKeyValuePair";
				case "System.Collections.Specialized.INotifyCollectionChanged":
					return "Windows.UI.Xaml.Interop.INotifyCollectionChanged";
			}

			return null;
		}

		protected void BuildProperties(INamedTypeSymbol type, IndentedStringBuilder b, PlatformSymbols<INamedTypeSymbol> types)
		{
			foreach (var property in type.GetMembers().OfType<IPropertySymbol>())
			{
				if (SkipProperty(property))
				{
					continue;
				}

				var allMembers = GetAllGetNonGeneratedMembers(types, property.Name, q => q?.FirstOrDefault(p => SymbolMatchingHelpers.AreMatching(property, p)));

				var staticQualifier = ((property.GetMethod?.IsStatic ?? false) || (property.SetMethod?.IsStatic ?? false)) ? "static " : "";

				if (allMembers.HasUndefined)
				{
					// Skip generating stubs for collection properties (e.g., indexer)
					// on types whose base class already provides them.
					if (_skipCollectionInterfaceImplementationTypes.Contains(type.ToString())
						&& IsCollectionInterfaceMember(property, type))
					{
						b.AppendLineInvariant($"// Skipping collection property provided by base class: {property.Name}");
						continue;
					}

					allMembers.AppendIf(b);

					if (type.TypeKind == TypeKind.Interface)
					{
						using (b.BlockInvariant($"{MapWinAppSDKTypes(SanitizeType(property.Type))} {property.Name}"))
						{
							if (property.GetMethod != null)
							{
								b.AppendLineInvariant($"get;");
							}

							if (property.SetMethod != null)
							{
								b.AppendLineInvariant($"set;");
							}
						}
					}
					else
					{
						b.AppendLineInvariant($"[global::Uno.NotImplemented({allMembers.GenerateNotImplementedList()})]");

						bool isDependencyPropertyDeclaration = property.IsStatic
							&& property.Name.EndsWith("Property", StringComparison.Ordinal)
							&& SymbolEqualityComparer.Default.Equals(property.Type, _dependencyPropertySymbol);

						if (isDependencyPropertyDeclaration)
						{
							var propertyName = property.Name.Substring(0, property.Name.LastIndexOf("Property", StringComparison.Ordinal));

							var getAttached = property.ContainingType.GetMembers("Get" + propertyName).OfType<IMethodSymbol>().FirstOrDefault();
							var getLocal = property.ContainingType.GetMembers(propertyName).OfType<IPropertySymbol>().FirstOrDefault();

							if (getLocal != null || getAttached != null)
							{
								var attachedModifier = getAttached != null ? "Attached" : "";
								var propertyType = getAttached?.ReturnType ?? getLocal?.Type;
								var propertyDisplayType = MapWinAppSDKTypes(propertyType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));

								b.AppendLineInvariant($"{GetAccessModifier(property)}{staticQualifier}{SanitizeType(property.Type)} {property.Name} {{{{ get; }}}} =");

								b.AppendLineInvariant($"{BaseXamlNamespace}.DependencyProperty.Register{attachedModifier}(");

								if (getAttached == null)
								{
									b.AppendLineInvariant($"\tnameof({propertyName}), typeof({propertyDisplayType}),");
								}
								else
								{
									//attached properties do not have a corresponding property
									b.AppendLineInvariant($"\t\"{propertyName}\", typeof({propertyDisplayType}),");
								}

								b.AppendLineInvariant($"\ttypeof({property.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}),");

								// FrameworkPropertyMetadata takes an object, so default(T) would box on every registration.
								var defaultValue = propertyType.SpecialType switch
								{
									SpecialType.System_Int32 => "global::Uno.UI.Helpers.Boxes.IntBoxes.Zero",
									SpecialType.System_Boolean => "global::Uno.UI.Helpers.Boxes.BoolBoxes.False",
									SpecialType.System_Double => "global::Uno.UI.Helpers.Boxes.DoubleBoxes.Zero",
									_ => $"default({propertyDisplayType})",
								};

								b.AppendLineInvariant($"\tnew {BaseXamlNamespace}.FrameworkPropertyMetadata({defaultValue}));");
							}
							else
							{
								b.AppendLineInvariant($"// Generating stub {property.Name} which has no C# getter");
								b.AppendLineInvariant($"internal static object {property.Name} {{{{ get; }}}}");
							}
						}
						else if (
							!property.IsStatic
							&& property.ContainingType.GetMembers(property.Name + "Property").Any()
						)
						{
							using (b.BlockInvariant($"{GetAccessModifier(property)}{staticQualifier}{MapWinAppSDKTypes(SanitizeType(property.Type))} {property.Name}"))
							{
								if (property.GetMethod != null)
								{
									using (b.BlockInvariant($"get"))
									{
										b.AppendLineInvariant($"return ({MapWinAppSDKTypes(SanitizeType(property.Type))})this.GetValue({property.Name}Property);");
									}
								}

								if (property.SetMethod != null)
								{
									using (b.BlockInvariant($"set"))
									{
										var setterValue = property.Type.SpecialType is SpecialType.System_Int32 or SpecialType.System_Double or SpecialType.System_Boolean
											? "global::Uno.UI.Helpers.Boxes.Boxer.Box(value)"
											: "value";

										b.AppendLineInvariant($"this.SetValue({property.Name}Property, {setterValue});");
									}
								}
							}
						}
						else
						{
							string accessModifier = property.ExplicitInterfaceImplementations.IsEmpty ? GetAccessModifier(property) : string.Empty;
							string propertyName;

							if (property.IsIndexer)
							{
								var parms = string.Join(", ", property.GetMethod?.Parameters.Select(p => $"{TransformType(p.Type)} {SanitizeParameter(p.Name)}") ?? Array.Empty<string>());
								propertyName = $"this[{parms}]";
							}
							else
							{
								if (property.ExplicitInterfaceImplementations.IsEmpty)
								{
									propertyName = property.Name;
								}
								else
								{
									var explicitImpl = property.ExplicitInterfaceImplementations.Single();
									var interfaceSymbol = (INamedTypeSymbol)explicitImpl.ContainingSymbol;
									propertyName = $"{MapWinAppSDKTypes(SanitizeType(interfaceSymbol))}.{explicitImpl.Name}";
								}
							}

							using (b.BlockInvariant($"{accessModifier}{staticQualifier}{MapWinAppSDKTypes(SanitizeType(property.Type))} {propertyName}"))
							{
								if (property.GetMethod != null)
								{
									using (b.BlockInvariant($"get"))
									{
										BuildNotImplementedException(b, property, true);
									}
								}

								if (property.SetMethod != null)
								{
									using (b.BlockInvariant($"set"))
									{
										BuildNotImplementedException(b, property, false);
									}
								}
							}
						}
					}

					using (b.Indent(-b.CurrentLevel))
					{
						b.AppendLineInvariant($"#endif");
					}
				}
				else
				{
					b.AppendLineInvariant($"// Skipping already declared property {property.Name}");
				}
			}
		}

		private bool SkipProperty(IPropertySymbol property)
		{
			if (property.Name.StartsWith("WinRT.IWinRTObject", StringComparison.Ordinal))
			{
				// These are implementations of IWinRTObject interface, which we want to ignore.
				return true;
			}

			if (!property.ExplicitInterfaceImplementations.IsEmpty && property.ExplicitInterfaceImplementations.All(p => p.ContainingSymbol.DeclaredAccessibility != Accessibility.Public))
			{
				// For public types implementing a non-public interface explicitly, the explicit implementation should be skipped.
				return true;
			}

			if (property.ContainingType.Name == "WebView2")
			{
				switch (property.Name)
				{
					case "CoreWebView2":
						return true;
				}
			}

			if (property.ContainingType.Name == "Setter")
			{
				switch (property.Name)
				{
					// This is ignored until Value becomes an actual DP, tracked by uno-private#2292.
					// Uno keeps the value in a field, and generating the stub would register
					// "Value" on Setter a second time, throwing from the type initializer.
					case "ValueProperty":
						return true;
				}
			}

			if (property.ContainingType.Name == "RelativeSource")
			{
				switch (property.Name)
				{
					case "TemplatedParent":
						return true;
				}
			}

			if (property.ContainingType.Name == "ExpCompositionContent")
			{
				switch (property.Name)
				{
					case "InputSite":
						// Member uses the experimental Input layer from UAP
						return true;
				}
			}

			if (property.ContainingType.Name == "ExpCompositionContent")
			{
				switch (property.Name)
				{
					case "InputSite":
						// Member uses the experimental Input layer from UAP
						return true;
				}
			}

			if (property.ContainingType.Name == "ScrollControllerInteractionRequestedEventArgs")
			{
				switch (property.Name)
				{
					case "PointerPoint":
						// Member uses the experimental Input layer from UAP
						return true;
				}
			}

			if (property.ContainingType.Name == "CoreInkPresenterHost")
			{
				switch (property.Name)
				{
					case "RootVisual":
						// Member uses the experimental Input layer from UAP
						return true;
				}
			}

			if (property.ContainingType.Name == "AppWindowFrame")
			{
				switch (property.Name)
				{
					case "DragRegionVisuals":
						// Member uses the experimental Input layer from UAP
						return true;
				}
			}

			if (property.ContainingType.Name == "MediaPlayerSurface")
			{
				switch (property.Name)
				{
					// Will not be implemented in the UWP API set
					case "CompositionSurface":
					case "Compositor":
						return true;
				}
			}

			return false;
		}

		private object SanitizeParameter(string name)
			=> name switch
			{
				"event" => "@event",
				"object" => "@object",
				_ => name
			};

		private string SanitizeType(ITypeSymbol type)
		{
			var result = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

			return result;
		}

		private static string MapWinAppSDKTypes(string typeName)
		{
			return typeName switch
			{
				//"global::Windows.Foundation.Collections.IIterable" => "global::System.Collections.Generic.IEnumerable",
				//"global::Windows.Foundation.IAsyncOperation" => "global::System.Threading.Tasks.Task",
				//"global::Windows.Foundation.IAsyncAction" => "global::System.Threading.Tasks.Task",
				//"global::Windows.Foundation.Collections.IMapView" => "global::System.Collections.Generic.IReadOnlyDictionary",
				//"global::Windows.Foundation.Collections.IMap" => "global::System.Collections.Generic.IDictionary",
				//"global::Windows.Foundation.IReference" => "global::System.Nullable",
				//"global::Windows.Foundation.Collections.IVectorView" => "global::System.Collections.Generic.IReadOnlyList",
				//"global::Windows.Foundation.Collections.IVector" => "global::System.Collections.Generic.IList",
				//"global::Windows.Foundation.DateTime" => "global::System.DateTimeOffset",
				//"global::Windows.Foundation.EventHandler" => "global::System.EventHandler",
				//"global::Windows.Foundation.TimeSpan" => "global::System.TimeSpan",
				//"global::Windows.Foundation.Collections.IKeyValuePair" => "global::System.Collections.Generic.KeyValuePair",
				//"global::Windows.UI.Xaml.Interop.TypeName" => "global::System.Type",
				//"global::Windows.Foundation.Uri" => "global::System.Uri",
				//"global::Windows.Foundation.ICloseable" => "global::System.IDisposable",
				"global::Windows.UI.Xaml.Input.ICommand" => "global::System.Windows.Input.ICommand",
				"global::Microsoft.UI.Xaml.Input.ICommand" => "global::System.Windows.Input.ICommand",
				"global::Microsoft.UI.Xaml.Interop.INotifyCollectionChanged" => "global::System.Collections.Specialized.INotifyCollectionChanged",
				"global::Microsoft.UI.Xaml.Data.INotifyPropertyChanged" => "global::System.ComponentModel.INotifyPropertyChanged",
				"global::Microsoft.UI.Xaml.Data.PropertyChangedEventHandler" => "global::System.ComponentModel.PropertyChangedEventHandler",
				_ => typeName,
			};
		}

		private IEnumerable<ISymbol> GetNonGeneratedMembers(ITypeSymbol symbol, string name)
		{
			var current = symbol
				?.GetMembers(name)
				.Where(m => m.Locations.None(l => l.SourceTree?.FilePath?.Contains("\\Generated\\") ?? false)) ?? Array.Empty<ISymbol>();

			foreach (var memberSymbol in current)
			{
				yield return memberSymbol;
			}

			// Constructors are not inherited: a base type's ctor must not satisfy a derived type's.
			if (
				name != WellKnownMemberNames.InstanceConstructorName
				&& symbol?.BaseType != null
				&& !SymbolEqualityComparer.Default.Equals(symbol.BaseType, _iOSBaseSymbol)
				&& !SymbolEqualityComparer.Default.Equals(symbol.BaseType, _tvOSBaseSymbol)
				&& !SymbolEqualityComparer.Default.Equals(symbol.BaseType, _androidBaseSymbol)
			)
			{
				foreach (var memberSymbol in GetNonGeneratedMembers(symbol.BaseType, name))
				{
					yield return memberSymbol;
				}
			}
		}

		private IMethodSymbol FindMatchingMethod(ITypeSymbol symbol, IMethodSymbol sourceMethod)
		{
			var q = GetNonGeneratedMembers(symbol, sourceMethod.Name)?.OfType<IMethodSymbol>();

			if (sourceMethod?.ContainingSymbol?.Name == "RelativePanel")
			{
				return q.FirstOrDefault();
			}
			else
			{
				return q.FirstOrDefault(m => SymbolMatchingHelpers.AreMatching(sourceMethod, m));
			}
		}

		static Dictionary<(string projectFile, string targetFramework), Compilation> _projects
			= new();

		private static async Task<Compilation> LoadProject(string projectFile, string targetFramework)
		{
			var key = (projectFile, targetFramework);

			if (_projects.TryGetValue(key, out var compilation))
			{
				Console.WriteLine($"Using cached compilation for {projectFile} and {targetFramework}");
				return compilation;
			}

			compilation = await InnerLoadProject(projectFile, targetFramework);
			_projects[key] = compilation;
			var externalCompilationReferences = compilation.ExternalReferences.OfType<CompilationReference>().Select(r => r.Display).ToArray();
			// The top Uno.UI heads (Skia/Reference) pull in the full platform-layered graph; the Uno.WinRT
			// head used for native/WASM symbols sits on top of Uno.Foundation and Uno.UI.Dispatching.
			// Asserting Uno.UI.Dispatching is load-bearing: native/WASM Dispatching symbols are resolved
			// transitively through this head, so a missing reference would otherwise silently strip the
			// Microsoft.UI.Dispatching native #if defines instead of failing the restore loudly.
			var isTopProject = projectFile.Replace('/', '\\').Contains(@"\Uno.UI\Uno.UI.", StringComparison.Ordinal);
			string[] expectedRefs = isTopProject
				? ["Uno.Foundation", "Uno.WinRT", "Uno.UI.Composition", "Uno.UI.Dispatching"]
				: ["Uno.Foundation", "Uno.UI.Dispatching"];
			foreach (var expectedRef in expectedRefs)
			{
				if (!externalCompilationReferences.Contains(expectedRef))
				{
					// If you hit this, ensure projectFile was restored. If it wasn't and `obj/project.assets.json` is missing,
					// the target IncludeTransitiveProjectReferences will not be run, and we can end up with missing assemblies.
					// Another reason for hitting this is if you define UnoTargetFrameworkOverride, say to net7.0.
					// This will cause project.assets.json to have `net7.0` instead of `net7.0-platform` which
					// breaks ResolvePackageAssets target and cause it to not produce TransitiveProjectReferences
					throw new Exception($"{expectedRef} not found when loading '{projectFile} ({targetFramework})'");
				}
			}

			return compilation;
		}

		private static async Task<Compilation> LoadWinAppSDKReferenceProject(string referencesFile)
		{
			var ws = new AdhocWorkspace();

			var p = ws.AddProject("winappsdkref", LanguageNames.CSharp);
			_winuiReferences = File.ReadAllLines(referencesFile).Select(reference => MetadataReference.CreateFromFile(reference));
			// Add .NET ref assemblies to make sure things like System.Object are properly resolved and are not error symbols.
			p = p.AddMetadataReferences(_winuiReferences.Concat(Basic.Reference.Assemblies.Net100.References.All));
			return await p.GetCompilationAsync();
		}

		private static async Task<Compilation> InnerLoadProject(string projectFile, string targetFramework)
		{
			var projectFileName = Path.GetFileName(projectFile);
			Console.WriteLine($"Loading for {targetFramework}: {projectFileName}");

			var properties = new Dictionary<string, string>
			{
				// { "VisualStudioVersion", "15.0" },
				// Important to load with Release.
				// The projects should be restored for the generator to function properly.
				// The BuildSyncGenerator target in Uno.UI.Build.csproj will restore for Release.
				{ "Configuration", "Release" },
				//{ "BuildingInsideVisualStudio", "true" },
				{ "SkipUnoResourceGeneration", "true" }, // Required to avoid loading a non-existent task
				{ "DocsGeneration", "true" }, // Detect that source generation is running
				{ "LangVersion", CSharpLangVersion },
				{ "NoBuild", "True" },
				{ "RunAnalyzers", "false" },
				{ "SyncGeneratorRunning", "true" }
				//{ "DesignTimeBuild", "true" },
				//{ "UseHostCompilerIfAvailable", "false" },
				//{ "UseSharedCompilation", "false" },
			};

			if (targetFramework != null)
			{
				properties.Add("TargetFramework", targetFramework);
			}

			var ws = MSBuildWorkspace.Create(properties);

			// Referenced projects must load as projects, not as metadata: the generator resolves
			// non-generated members to decide what to stub, and a metadata reference hides the
			// internals it needs to see. Leaving this on makes Roslyn prefer a referenced project's
			// compiled output when one happens to exist, which silently degrades those references
			// and trips the assertion in LoadProject on any tree that has been built.
			ws.LoadMetadataForReferencedProjects = false;

			ws.WorkspaceFailed +=
				(s, e) => Console.WriteLine(e.Diagnostic.ToString());

			// NOTE: msbuildLogger doesn't work in 4.9
			// https://github.com/dotnet/roslyn/issues/72202
			// https://github.com/dotnet/roslyn/discussions/71950
			var project = await ws.OpenProjectAsync(projectFile, msbuildLogger: new BinaryLogger() { Parameters = Path.Combine(Directory.GetCurrentDirectory(), "binlogs", $"{projectFileName}_{targetFramework}.binlog") });

			var metadataLessProjects = ws
				.CurrentSolution
				.Projects
				.Where(p => p.MetadataReferences.None())
				.ToArray();

			if (metadataLessProjects.Length > 0)
			{
				// In this case, this may mean that Rolsyn failed to execute some msbuild task that loads the
				// references in a UWA project (or NuGet 3.0+ with project.json, more specifically). For these
				// projects, references are materialized through a task using a output parameter that injects
				// "References" nodes. If this task fails, no references are loaded, and simple type resolution
				// such "int?" may fail.

				// Additionally, it may happen that projects are loaded using the callee's Configuration/Platform, which
				// may not exist in all projects. This can happen if the project does not have a proper
				// fallback mechanism in place.

				SourceGeneration.Host.ProjectLoader.LoadProjectDetails(projectFile, "Debug");

				throw new InvalidOperationException(
					$"The project(s) {metadataLessProjects.Select(p => p.Name).JoinBy(",")} did not provide any metadata reference. " +
					"This may be due to an invalid path, such as $(SolutionDir) being used in the csproj; try using relative paths instead." +
					"This may also be related to a missing default configuration directive. Refer to the Uno.SourceGenerator Readme.md file for more details."
				);
			}

			var compilation = await project.GetCompilationAsync();
			return RunMemberGenerators(compilation, project.ParseOptions as CSharpParseOptions);
		}

		private const string MixinGeneratorsNamespace = "Uno.UI.SourceGenerators.Mixins";

		private static ISourceGenerator[] _memberGenerators;

		/// <summary>
		/// Runs the source generators from Uno.UI.SourceGenerators.Internal that emit members
		/// (the mixins, e.g. Popup.IsOpen, and [GeneratedDependencyProperty] DPs, e.g. Canvas.LeftProperty)
		/// so they are present in the compilation consumed by GetNonGeneratedMembers. Without this,
		/// the sync tool would re-emit NotImplemented stubs that conflict with the generator output.
		/// </summary>
		private static Compilation RunMemberGenerators(Compilation compilation, CSharpParseOptions parseOptions)
		{
			if (compilation is not CSharpCompilation)
			{
				return compilation;
			}

			var generators = _memberGenerators ??= LoadMemberGenerators();
			var driver = CSharpGeneratorDriver.Create(generators, parseOptions: parseOptions);
			driver.RunGeneratorsAndUpdateCompilation(compilation, out var updatedCompilation, out var diagnostics);

			foreach (var diagnostic in diagnostics)
			{
				if (diagnostic.Severity >= DiagnosticSeverity.Warning)
				{
					Console.WriteLine($"[generator] {diagnostic}");
				}
			}

			return updatedCompilation;
		}

		private static ISourceGenerator[] LoadMemberGenerators()
		{
			// Referenced at compile time, so renaming or moving the generator breaks this build rather than the stubs.
			var dependencyPropertyGeneratorType = typeof(global::Uno.UI.SourceGenerators.DependencyObject.DependencyPropertyGenerator);

			var generators = new List<ISourceGenerator>();
			var hasDependencyPropertyGenerator = false;
			var hasMixinGenerator = false;
			foreach (var type in dependencyPropertyGeneratorType.Assembly.GetTypes())
			{
				// The assembly also contains generators that must not run here (e.g. TSBindingsGenerator).
				var isDependencyPropertyGenerator = type == dependencyPropertyGeneratorType;
				if (type.Namespace != MixinGeneratorsNamespace && !isDependencyPropertyGenerator)
				{
					continue;
				}

				if (type.GetCustomAttribute<GeneratorAttribute>() == null)
				{
					continue;
				}

				var instance = Activator.CreateInstance(type);
				if (instance is IIncrementalGenerator incremental)
				{
					generators.Add(incremental.AsSourceGenerator());
				}
				else if (instance is ISourceGenerator sourceGen)
				{
					generators.Add(sourceGen);
				}
				else
				{
					continue;
				}

				hasDependencyPropertyGenerator |= isDependencyPropertyGenerator;
				hasMixinGenerator |= !isDependencyPropertyGenerator;
			}

			// Without them, every generated member looks undeclared and would be stubbed again, which breaks Uno.UI.
			if (!hasDependencyPropertyGenerator)
			{
				throw new InvalidOperationException($"The source generator '{dependencyPropertyGeneratorType.FullName}' could not be loaded from '{dependencyPropertyGeneratorType.Assembly.Location}'.");
			}

			if (!hasMixinGenerator)
			{
				throw new InvalidOperationException($"No source generator was found in the '{MixinGeneratorsNamespace}' namespace of '{dependencyPropertyGeneratorType.Assembly.Location}'.");
			}

			return generators.ToArray();
		}

		public static IEnumerable<INamedTypeSymbol> GetNamespaceTypes(INamespaceSymbol sym)
		{
			foreach (var child in sym.GetTypeMembers())
			{
				yield return child;
			}

			foreach (var ns in sym.GetNamespaceMembers())
			{
				foreach (var child2 in GetNamespaceTypes(ns))
				{
					yield return child2;
				}
			}
		}

		private static void RegisterAssemblyLoader()
		{
			// Force assembly loader to consider siblings, when running in a separate appdomain.
			ResolveEventHandler localResolve = (s, e) =>
			{
				if (e.Name == "Mono.Runtime")
				{
					// Roslyn 2.0 and later checks for the presence of the Mono runtime
					// through this check.
					return null;
				}

				var assembly = new AssemblyName(e.Name);
				var basePath = Path.GetDirectoryName(new Uri(typeof(Generator).Assembly.Location).LocalPath);

				Console.WriteLine($"Searching for [{assembly}] from [{basePath}]");

				// Ignore resource assemblies for now, we'll have to adjust this
				// when adding globalization.
				if (assembly.Name.EndsWith(".resources", StringComparison.Ordinal))
				{
					return null;
				}

				// Lookup for the highest version matching assembly in the current app domain.
				// There may be an existing one that already matches, even though the
				// fusion loader did not find an exact match.
				var loadedAsm = (
									from asm in AppDomain.CurrentDomain.GetAssemblies()
									where asm.GetName().Name == assembly.Name
									orderby asm.GetName().Version descending
									select asm
								).ToArray();

				if (loadedAsm.Length > 1)
				{
					var duplicates = loadedAsm
						.Skip(1)
						.Where(a => a.GetName().Version == loadedAsm[0].GetName().Version)
						.ToArray();

					if (duplicates.Length != 0)
					{
						Console.WriteLine($"Selecting first occurrence of assembly [{e.Name}] which can be found at [{duplicates.Select(d => d.Location).JoinBy("; ")}]");
					}

					return loadedAsm[0];
				}
				else if (loadedAsm.Length == 1)
				{
					return loadedAsm[0];
				}

				Assembly LoadAssembly(string filePath)
				{
					if (File.Exists(filePath))
					{
						try
						{
							var output = Assembly.LoadFrom(filePath);

							Console.WriteLine($"Loaded [{output.GetName()}] from [{output.Location}]");

							return output;
						}
						catch (Exception ex)
						{
							Console.WriteLine($"Failed to load [{assembly}] from [{filePath}]", ex);
							return null;
						}
					}
					else
					{
						return null;
					}
				}

				var paths = new[] {
					Path.Combine(basePath, assembly.Name + ".dll"),
					Path.Combine(MSBuildBasePath, assembly.Name + ".dll"),
				};

				return paths
					.Select(LoadAssembly)
					.Where(p => p != null)
					.FirstOrDefault();
			};

			AppDomain.CurrentDomain.AssemblyResolve += localResolve;
			AppDomain.CurrentDomain.TypeResolve += localResolve;
		}
	}
}
