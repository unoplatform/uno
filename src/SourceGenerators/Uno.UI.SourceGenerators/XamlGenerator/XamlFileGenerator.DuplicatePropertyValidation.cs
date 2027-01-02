#nullable enable

using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Uno.UI.SourceGenerators.XamlGenerator;

internal partial class XamlFileGenerator
{
	/// <summary>
	/// Members that have been detected as duplicate property assignments. Skipped during code
	/// generation to avoid emitting C# that would itself fail to compile (CS1912 duplicate
	/// member initialization), so the user only sees the meaningful XLS0501 error.
	/// </summary>
	private readonly HashSet<XamlMemberDefinition> _duplicatePropertyMembers = new();

	/// <summary>
	/// Validates that no property is set more than once on any element of the given XAML tree.
	/// </summary>
	/// <remarks>
	/// Mirrors WinUI behavior (<c>AG_E_PARSER2_OW_DUPLICATE_MEMBER</c>): "The property 'X' is set
	/// more than once" is raised whether the duplicate comes from attribute syntax,
	/// property-element syntax, or implicit child content (because the [ContentProperty] is
	/// resolved to the same property name as an explicit member).
	/// </remarks>
	private void ValidateNoDuplicateProperties(XamlObjectDefinition root)
	{
		_generatorContext.CancellationToken.ThrowIfCancellationRequested();

		ValidateDuplicatePropertiesOnObject(root);

		foreach (var child in root.Objects)
		{
			ValidateNoDuplicateProperties(child);
		}

		foreach (var member in root.Members)
		{
			foreach (var memberObject in member.Objects)
			{
				ValidateNoDuplicateProperties(memberObject);
			}
		}
	}

	private void ValidateDuplicatePropertiesOnObject(XamlObjectDefinition obj)
	{
		// Most elements stop here, before any type lookup or allocation.
		if (obj.Members.Count < 2)
		{
			return;
		}

		// Skip markup-extension references that have no real "property" semantics.
		if (obj.Type.Name is "StaticResource" or "ThemeResource" or "CustomResource")
		{
			return;
		}

		var type = FindType(obj.Type);
		if (type is null)
		{
			return;
		}

		// Skip types where _UnknownContent is intentionally a list of items / a visual tree
		// rather than a single property assignment.
		if (IsType(type, Generation.ResourceDictionarySymbol.Value) || IsType(type, Generation.FrameworkTemplateSymbol.Value))
		{
			return;
		}

		var contentProperty = FindContentProperty(type);

		var seenMembers = new HashSet<(object? Owner, string Name)>();

		foreach (var member in obj.Members)
		{
			var memberName = member.Member.Name;

			if (memberName is "_Initialization" or "_PositionalParameters")
			{
				continue;
			}

			// XAML directives (x:Key, x:Name, x:Uid, x:Class, etc.) live in the XAML language namespace.
			// Synthetic members like "_UnknownContent" also report that namespace from the parser, so we
			// must not skip them here — only true directives whose names are recognized as such.
			if (member.Member.PreferredXamlNamespace == XamlConstants.XamlXmlNamespace
				&& memberName != XamlConstants.UnknownContent)
			{
				continue;
			}

			if (GetPropertyKey(obj, type, member, contentProperty) is not { } key)
			{
				continue;
			}

			if (!seenMembers.Add(key))
			{
				var displayName = key.Owner is null ? key.Name : $"{member.Member.DeclaringType!.Name}.{key.Name}";

				AddError(
					$"The property '{displayName}' is set more than once",
					member,
					XamlCodeGenerationDiagnostics.DuplicatePropertyRule);
				_duplicatePropertyMembers.Add(member);
			}
		}
	}

	/// <summary>
	/// Gets the identity of the property set by the member, or null when the member doesn't set one.
	/// </summary>
	/// <remarks>
	/// WinUI compares resolved properties, not names (XamlDomValidator, ObjectWriter::Logic_DuplicatePropertyCheck).
	/// The owner is null for the element's own properties, so that attribute, property-element and implicit
	/// content forms match, and is the declaring type for attached properties.
	/// Keep in sync with XamlObjectBuilder.GetPropertyKey (Uno.UI): the parsed XAML types differ, so the code can't be shared.
	/// </remarks>
	private (object? Owner, string Name)? GetPropertyKey(XamlObjectDefinition obj, INamedTypeSymbol type, XamlMemberDefinition member, IPropertySymbol? contentProperty)
	{
		var name = member.Member.Name;

		if (name == XamlConstants.UnknownContent)
		{
			return contentProperty is null || IsEffectivelyEmptyImplicitContent(member) ? null : (null, contentProperty.Name);
		}

		var declaringType = member.Member.DeclaringType;
		if (declaringType is null || declaringType == obj.Type)
		{
			return (null, name);
		}

		var owner = FindType(declaringType);
		if (owner is not null && IsType(type, owner) && !IsAttachedProperty(member))
		{
			return (null, name);
		}

		return ((object?)owner ?? declaringType, name);
	}

	private static bool IsEffectivelyEmptyImplicitContent(XamlMemberDefinition member)
	{
		// Direct-value case: empty/whitespace string and no child objects.
		if (member.Objects.Count == 0)
		{
			return member.Value is null
				|| (member.Value is string s && string.IsNullOrWhiteSpace(s));
		}

		// Wrapped-text case: for TextBlock/Span/Run/Bold/Italic/Underline/Hyperlink/Paragraph
		// the parser converts literal text inside _UnknownContent into Run objects with the
		// text in their Text member. If every wrapped Run holds only whitespace, treat the
		// member as empty so that whitespace surrounding a property-element does not get
		// interpreted as a duplicate Inlines/Text assignment.
		foreach (var obj in member.Objects)
		{
			if (obj.Type.Name != "Run")
			{
				return false;
			}

			var textMember = obj.Members.Find(static m => m.Member.Name == "Text");
			if (textMember?.Value is not string runText || !string.IsNullOrWhiteSpace(runText))
			{
				return false;
			}
		}

		return true;
	}
}
