#nullable enable

using Windows.Graphics.Effects;
using System.Collections.Generic;

namespace Microsoft.UI.Composition;

public partial class CompositionEffectBrush : CompositionBrush
{
	private const string SourceParametersPropertyName = "SourceParameters";

	private IGraphicsEffect _effect;
	//private IEnumerable<string> _animatableProperties; // TODO: Uncomment and implement this when we implement Composition animations

	private Dictionary<string, CompositionBrush> _sourceParameters;

	internal CompositionEffectBrush(Compositor compositor, IGraphicsEffect graphicsEffect, IEnumerable<string>? animatableProperties = null) : base(compositor)
	{
		_effect = graphicsEffect;
		//_animatableProperties = animatableProperties; // TODO (see the TODO note above)

		_sourceParameters = new();
	}

	public CompositionBrush? GetSourceParameter(string name) => _sourceParameters.TryGetValue(name, out var result) ? result : null;

	public void SetSourceParameter(string name, CompositionBrush source)
	{
		_sourceParameters.TryGetValue(name, out var oldSource);
		if (oldSource == source)
		{
			return;
		}

		_sourceParameters[name] = source;

		// Tracked like a property, so that a change inside the source reaches this brush too.
		OnCompositionPropertyChanged(oldSource, source, SourceParametersPropertyName);
		OnPropertyChanged(SourceParametersPropertyName, isSubPropertyChange: false);
	}
}
