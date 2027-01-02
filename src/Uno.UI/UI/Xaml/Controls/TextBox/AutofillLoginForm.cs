#nullable enable

using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Uno.UI.Xaml.Controls;

/// <summary>
/// Finds the login forms among the text inputs of a window, so that every platform password manager (Android autofill,
/// iOS Password AutoFill) gets the same username and password fields.
/// </summary>
internal static class AutofillLoginForm
{
	// For adjacent bounds that overlap by rounding.
	private const double RoundingTolerance = 1;

	/// <param name="Bounds">In any unit, the same one for all the fields.</param>
	internal readonly record struct Field(bool IsPassword, bool AcceptsReturn, Rect Bounds, bool IsVisible);

	// Collapsed itself or through an ancestor. The fields of a page navigated away from are unloaded instead.
	internal static bool IsEffectivelyVisible(TextBoxCore textBox)
		=> textBox.Owner.Visibility == Visibility.Visible && textBox.Owner.AreAllAncestorsVisible();

	/// <summary>The login pairs among the given inputs, measured in logical pixels within their window.</summary>
	internal static List<(TextBoxCore Username, TextBoxCore Password)> GetLoginPairs(IReadOnlyList<TextBoxCore> inputs)
	{
		var fields = new Field[inputs.Count];
		for (var i = 0; i < inputs.Count; i++)
		{
			var input = inputs[i];
			var isVisible = IsEffectivelyVisible(input);
			fields[i] = new(input.IsPassword, input.AcceptsReturn, isVisible ? input.Owner.GetAbsoluteBoundsRect() : default, isVisible);
		}

		var pairs = new List<(TextBoxCore, TextBoxCore)>();
		foreach (var (username, password) in GetLoginPairs(fields))
		{
			pairs.Add((inputs[username], inputs[password]));
		}

		return pairs;
	}

	// The username of a login form is the single visible field right above a password field and overlapping it horizontally.
	// Nothing is guessed when several fields share that row above the password (e.g. first name | last name), or when the
	// field above is a password or a multi-line input. A field beside the form (in another pane) doesn't count.
	internal static List<(int Username, int Password)> GetLoginPairs(IReadOnlyList<Field> fields)
	{
		var pairs = new List<(int, int)>();
		for (var p = 0; p < fields.Count; p++)
		{
			if (fields[p] is not { IsVisible: true, IsPassword: true, Bounds: var password })
			{
				continue;
			}

			var above = -1;
			for (var i = 0; i < fields.Count; i++)
			{
				if (i == p || !fields[i].IsVisible)
				{
					continue;
				}

				var rect = fields[i].Bounds;
				if (rect.Bottom <= password.Top + RoundingTolerance
					&& rect.Left < password.Right
					&& rect.Right > password.Left
					&& (above < 0 || rect.Bottom > fields[above].Bounds.Bottom))
				{
					above = i;
				}
			}

			if (above < 0 || fields[above].IsPassword || fields[above].AcceptsReturn)
			{
				continue;
			}

			var candidate = fields[above].Bounds;
			var isAloneInItsRow = true;
			for (var i = 0; i < fields.Count && isAloneInItsRow; i++)
			{
				var rect = fields[i].Bounds;
				isAloneInItsRow = i == above
					|| !fields[i].IsVisible
					|| rect.Top + RoundingTolerance >= candidate.Bottom
					|| rect.Bottom <= candidate.Top + RoundingTolerance
					|| rect.Left >= password.Right
					|| rect.Right <= password.Left;
			}

			if (isAloneInItsRow)
			{
				pairs.Add((above, p));
			}
		}

		return pairs;
	}
}
