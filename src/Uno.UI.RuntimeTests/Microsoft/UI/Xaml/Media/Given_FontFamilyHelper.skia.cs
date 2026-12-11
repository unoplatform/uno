#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Composition.Drawing;
using Windows.UI.Text;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media;

[TestClass]
[RunsOnUIThread]
public class Given_FontFamilyHelper
{
	private const string PublicHelper = "Uno.UI.Xaml.Media.FontFamilyHelper";
	private const string PublicHelperAssembly = "Uno.UI.Runtime";

	[TestMethod]
	[DataRow(false, DisplayName = "by name")]
	[DataRow(true, DisplayName = "as a FontFamily")]
	[DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, PublicHelper, PublicHelperAssembly)]
	public async Task When_Preloaded_With_Family_Only_Then_The_Normal_Face_Is_Loaded(bool asFontFamily)
	{
		// Unique names, so neither call finds the other's face, or an earlier test's, in the font cache.
		var family = $"Uno Preload {Guid.NewGuid():N}";
		var reference = $"Uno Preload {Guid.NewGuid():N}";
		var original = FontProvider.Current;
		var provider = new RecordingProvider(original);
		FontProvider.Current = provider;
		try
		{
			var loaded = await (asFontFamily ? Preload(new FontFamily(family)) : Preload(family));
			var referenceLoaded = await Preload(reference, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal);

			Assert.AreEqual(referenceLoaded, loaded);
			Assert.AreEqual((FontWeights.Normal.Weight, FontStretch.Normal, FontStyle.Normal), provider.Faces[reference]);
			Assert.AreEqual(provider.Faces[reference], provider.Faces[family]);
		}
		finally
		{
			FontProvider.Current = original;
		}
	}

	[TestMethod]
	[DataRow(false, DisplayName = "by name")]
	[DataRow(true, DisplayName = "as a FontFamily")]
	[DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, PublicHelper, PublicHelperAssembly)]
	public async Task When_Preloaded_With_Family_Only_Before_A_Font_Provider_Is_Registered_Then_It_Reports_False(bool asFontFamily)
	{
		var family = $"Uno Preload {Guid.NewGuid():N}";
		var original = FontProvider.Current;
		Task<bool> preload;
		Task<bool> reference;
		try
		{
			FontProvider.Current = null!;
			preload = asFontFamily ? Preload(new FontFamily(family)) : Preload(family);
			reference = Preload(family, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal);
		}
		finally
		{
			FontProvider.Current = original;
		}

		Assert.IsFalse(await reference);
		Assert.IsFalse(await preload);
	}

	// The public helper is in the hosts' shared assembly, which this project doesn't reference: call it by its signature.
	[UnconditionalSuppressMessage("Trimming", "IL2057", Justification = "The tests keep the helper's public methods with DynamicDependency.")]
	[UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "The tests keep the helper's public methods with DynamicDependency.")]
	private static Task<bool> Preload(params object[] arguments)
	{
		var method = Type.GetType($"{PublicHelper}, {PublicHelperAssembly}", throwOnError: true)!
			.GetMethod("PreloadAsync", arguments.Select(argument => argument.GetType()).ToArray());
		Assert.IsNotNull(method, $"PreloadAsync({string.Join(", ", arguments.Select(argument => argument.GetType().Name))}) exists.");
		return (Task<bool>)method.Invoke(null, arguments)!;
	}

	// Records the face each family is resolved in, and answers with the default font in that face.
	private sealed class RecordingProvider(IFontProvider inner) : IFontProvider
	{
		public Dictionary<string, (ushort Weight, FontStretch Stretch, FontStyle Style)> Faces { get; } = new();

		public IFont? CreateFont(byte[] data, string? familyNameHint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
			=> inner.CreateFont(data, familyNameHint, weight, stretch, style, fontSize);

		public IFont? MatchFamily(string familyName, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
			=> inner.MatchFamily(familyName, weight, stretch, style, fontSize);

		public ValueTask<IFont?> MatchFamilyAsync(string familyName, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
		{
			if (!familyName.StartsWith("Uno Preload ", StringComparison.Ordinal))
			{
				return inner.MatchFamilyAsync(familyName, weight, stretch, style, fontSize);
			}

			Faces[familyName] = (weight.Weight, stretch, style);
			return new(inner.GetDefaultFont(weight, stretch, style, fontSize));
		}

		public ValueTask<IFont?> MatchCharacterAsync(int codepoint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
			=> inner.MatchCharacterAsync(codepoint, weight, stretch, style, fontSize);

		public IFont GetDefaultFont(FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
			=> inner.GetDefaultFont(weight, stretch, style, fontSize);
	}
}
