#nullable enable

using System;
using System.Numerics;

using static Microsoft.UI.Composition.SubPropertyHelpers;

namespace Microsoft.UI.Composition
{
	public partial class CompositionLineGeometry : CompositionGeometry
	{
		private Vector2 _start;
		private Vector2 _end;

		internal CompositionLineGeometry(Compositor compositor) : base(compositor)
		{

		}

		public Vector2 Start
		{
			get => _start;
			set => SetProperty(ref _start, value);
		}

		public Vector2 End
		{
			get => _end;
			set => SetProperty(ref _end, value);
		}

		internal override object GetAnimatableProperty(string propertyName, string subPropertyName)
		{
			if (propertyName.Equals(nameof(Start), StringComparison.OrdinalIgnoreCase))
			{
				return GetVector2(subPropertyName, Start);
			}
			else if (propertyName.Equals(nameof(End), StringComparison.OrdinalIgnoreCase))
			{
				return GetVector2(subPropertyName, End);
			}
			else
			{
				return base.GetAnimatableProperty(propertyName, subPropertyName);
			}
		}

		private protected override void SetAnimatableProperty(ReadOnlySpan<char> propertyName, ReadOnlySpan<char> subPropertyName, object? propertyValue)
		{
			if (propertyName.Equals(nameof(Start), StringComparison.OrdinalIgnoreCase))
			{
				Start = UpdateVector2(subPropertyName, Start, propertyValue);
			}
			else if (propertyName.Equals(nameof(End), StringComparison.OrdinalIgnoreCase))
			{
				End = UpdateVector2(subPropertyName, End, propertyValue);
			}
			else
			{
				base.SetAnimatableProperty(propertyName, subPropertyName, propertyValue);
			}
		}
	}
}
