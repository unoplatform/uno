using Microsoft.CodeAnalysis;

namespace Uno.UI.SourceGenerators.XamlGenerator
{
	public static class XamlCodeGenerationDiagnostics
	{
		internal const string Title = "XAML Generation Failed";
		internal const string MessageFormat = "{0}";
		internal const string XamlGenerationFailureDescription = "XAML Generation Failed.";
		internal const string XamlCategory = "XAML";
		internal const string ResourcesCategory = "Resources";

		public static readonly DiagnosticDescriptor GenericXamlErrorRule = new DiagnosticDescriptor(
#pragma warning disable RS2008 // Enable analyzer release tracking
																						   "UXAML0001",
#pragma warning restore RS2008 // Enable analyzer release tracking
																						   Title,
																						   MessageFormat,
																						   XamlCategory,
																						   DiagnosticSeverity.Error,
																						   isEnabledByDefault: true,
																						   description: XamlGenerationFailureDescription
																						  );

		public static readonly DiagnosticDescriptor GenericXamlWarningRule = new DiagnosticDescriptor(
#pragma warning disable RS2008 // Enable analyzer release tracking
																							 "UXAML0002",
#pragma warning restore RS2008 // Enable analyzer release tracking
																							 Title,
																							 MessageFormat,
																							 XamlCategory,
																							 DiagnosticSeverity.Warning,
																							 isEnabledByDefault: true,
																							 description: XamlGenerationFailureDescription
																							);

		public static readonly DiagnosticDescriptor ResourceParsingFailureRule = new DiagnosticDescriptor(
#pragma warning disable RS2008 // Enable analyzer release tracking
																							 "UXAML0003",
#pragma warning restore RS2008 // Enable analyzer release tracking
																							 Title,
																							 MessageFormat,
																							 ResourcesCategory,
																							 DiagnosticSeverity.Error,
																							 isEnabledByDefault: true,
																							 description: "Resource Generation Failed."
																							);
		public static readonly DiagnosticDescriptor InvalidXClassRule = new DiagnosticDescriptor(
#pragma warning disable RS2008 // Enable analyzer release tracking
																							 "UXAML0004",
#pragma warning restore RS2008 // Enable analyzer release tracking
																							 "Invalid x:Class Value",
																							 "{0}",
																							 XamlCategory,
																							 DiagnosticSeverity.Warning,
																							 isEnabledByDefault: true,
																							 description: "The x:Class attribute value is malformed and must include a namespace."
																							);

		public static readonly DiagnosticDescriptor AmbiguousGlobalTypeRule = new DiagnosticDescriptor(
#pragma warning disable RS2008 // Enable analyzer release tracking
																							 "UXAML0005",
#pragma warning restore RS2008 // Enable analyzer release tracking
																							 "Ambiguous Global XAML Type",
																							 "{0}",
																							 XamlCategory,
																							 DiagnosticSeverity.Error,
																							 isEnabledByDefault: true,
																							 description: "A type name used without an explicit xmlns prefix was found in multiple global namespaces. Use an explicit xmlns prefix to disambiguate."
																							);

		public static readonly DiagnosticDescriptor UnsupportedClrNamespaceRule = new DiagnosticDescriptor(
#pragma warning disable RS2008 // Enable analyzer release tracking
			"UXAML0006",
#pragma warning restore RS2008 // Enable analyzer release tracking
			"Unsupported XAML Namespace",
			"{0}",
			XamlCategory,
			DiagnosticSeverity.Error,
			isEnabledByDefault: true,
			description: "The WPF-style 'clr-namespace:' xmlns form is not supported. Use the WinUI 'using:' form instead."
		);

		public static readonly DiagnosticDescriptor RemovedConditionalXamlPrefixRule = new DiagnosticDescriptor(
#pragma warning disable RS2008 // Enable analyzer release tracking
			"UXAML0007",
#pragma warning restore RS2008 // Enable analyzer release tracking
			"Removed Conditional XAML Prefix",
			"{0}",
			XamlCategory,
			DiagnosticSeverity.Warning,
			isEnabledByDefault: true,
			description: "The conditional XAML prefix was removed in Uno Platform 7.0 and no longer selects a platform. Use the target-framework prefix that replaces it."
		);

		public static readonly DiagnosticDescriptor InaccessibleApiExtensionRule = new DiagnosticDescriptor(
#pragma warning disable RS2008 // Enable analyzer release tracking
			"UXAML0008",
#pragma warning restore RS2008 // Enable analyzer release tracking
			"Inaccessible ApiExtension registration",
			"The [assembly: ApiExtension] registration of '{0}' in '{1}' was skipped because '{2}' is not accessible from this project",
			XamlCategory,
			DiagnosticSeverity.Warning,
			isEnabledByDefault: true,
			description: "The application registers every [assembly: ApiExtension] of its references in its generated code, so the types an ApiExtension names must be public."
		);

		public static readonly DiagnosticDescriptor RemovedToolkitNamespaceRule = new DiagnosticDescriptor(
#pragma warning disable RS2008 // Enable analyzer release tracking
			"UXAML0009",
#pragma warning restore RS2008 // Enable analyzer release tracking
			"Removed Uno.UI.Toolkit XAML Namespace",
			"{0}",
			XamlCategory,
			DiagnosticSeverity.Warning,
			isEnabledByDefault: true,
			description: "The Uno.UI.Toolkit namespace was removed in Uno Platform 7.0 and its types moved to the Uno.UI.* namespaces. Point the xmlns at the namespace of the types the markup uses."
		);

		public static readonly DiagnosticDescriptor DuplicatePropertyRule = new DiagnosticDescriptor(
#pragma warning disable RS2008 // Enable analyzer release tracking
			"XLS0501",
#pragma warning restore RS2008 // Enable analyzer release tracking
			"The property is set more than once",
			MessageFormat,
			XamlCategory,
			DiagnosticSeverity.Error,
			isEnabledByDefault: true,
			description: "A property has been assigned more than once on the same element via attribute syntax, property element syntax, or implicit child content. The WinUI XAML compiler reports this as WMC0035."
		);
	}
}
