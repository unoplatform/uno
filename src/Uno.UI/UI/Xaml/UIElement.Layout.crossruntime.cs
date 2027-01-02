using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Uno.Foundation.Logging;
using Uno.UI;
using Uno.UI.Extensions;
using Uno.UI.Xaml;
using Windows.Foundation;

namespace Microsoft.UI.Xaml
{
	public partial class UIElement : DependencyObject
	{
		/// <summary>
		/// When set, measure and invalidate requests will not be propagated further up the visual tree, ie they won't trigger a re-layout.
		/// Used where repeated unnecessary measure/arrange passes would be unacceptable for performance (eg scrolling in a list).
		/// </summary>
		internal bool ShouldInterceptInvalidate { get; set; }

		// Exact MeasureCore/ArrangeCore execution counts for the UNO_LOG_FRAME_PHASES itemization; read and
		// reset by CompositionTarget's per-window print (UI-thread only, so plain increments).
		internal static int LayoutMeasureCoreCount;
		internal static int LayoutArrangeCoreCount;

		// In WinUI, this is in LayoutManager. For Uno, we make it static in FE for now.
		private protected static bool IsInNonClippingTree { get; set; }

		// Uno specific: set while measuring the content of an element with a finite width inside a non-clipping tree.
		private protected static bool HasWidthConstrainedAncestor { get; set; }

		public void InvalidateMeasure()
		{
			if (ShouldInterceptInvalidate || IsMeasureDirty || IsLayoutFlagSet(LayoutFlag.MeasuringSelf))
			{
				return;
			}

			if (_traceLayoutCycle && this.Log().IsEnabled(LogLevel.Warning))
			{
				this.Log().LogWarning($"[LayoutCycleTracing] InvalidateMeasure {this},{this.GetDebugName()}");
			}

			SetLayoutFlags(LayoutFlag.MeasureDirty);

			if (!IsMeasureDirtyPathDisabled)
			{
				InvalidateParentMeasureDirtyPath();
			}
			else
			{
				(this.GetParent() as UIElement)?.InvalidateMeasure();
				if (IsVisualTreeRoot)
				{
					XamlRoot.InvalidateMeasure();
				}
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void InvalidateMeasureDirtyPath()
		{
			if (IsMeasureDirtyOrMeasureDirtyPath)
			{
				return; // Already invalidated
			}

			SetLayoutFlags(LayoutFlag.MeasureDirtyPath);

			InvalidateParentMeasureDirtyPath();
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void InvalidateParentMeasureDirtyPath()
		{
			if (this.GetParent() is UIElement parent) //TODO: Should this use VisualTree.GetParent as fallback? https://github.com/unoplatform/uno/issues/8978
			{
				parent.InvalidateMeasureDirtyPath();
			}
			else if (IsVisualTreeRoot)
			{
				XamlRoot.InvalidateMeasure();
			}
		}

		public void InvalidateArrange()
		{
			if (ShouldInterceptInvalidate)
			{
				return;
			}

			if (IsArrangeDirty)
			{
				return; // Already dirty
			}

			if (_traceLayoutCycle)
			{
				if (this.Log().IsEnabled(LogLevel.Error))
				{
					this.Log().LogError($"[LayoutCycleTracing] InvalidateArrange {this},{this.GetDebugName()}");
				}

				if (this.Log().IsEnabled(LogLevel.Trace))
				{
					this.Log().Trace($"[LayoutCycleTracing] {Environment.StackTrace}");
				}
			}

			SetLayoutFlags(LayoutFlag.ArrangeDirty);

			if (!IsArrangeDirtyPathDisabled)
			{
				InvalidateParentArrangeDirtyPath();
			}
			else
			{
				(this.GetParent() as UIElement)?.InvalidateArrange();
				if (IsVisualTreeRoot)
				{
					XamlRoot.InvalidateArrange();
				}
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void InvalidateArrangeDirtyPath()
		{
			if (IsArrangeDirtyOrArrangeDirtyPath)
			{
				return; // Already invalidated
			}

			SetLayoutFlags(LayoutFlag.ArrangeDirtyPath);

			InvalidateParentArrangeDirtyPath();
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void InvalidateParentArrangeDirtyPath()
		{
			if (this.GetParent() is UIElement parent) //TODO: Should this use VisualTree.GetParent as fallback? https://github.com/unoplatform/uno/issues/8978
			{
				parent.InvalidateArrangeDirtyPath();
			}
			else //TODO: Why not check IsVisualTreeRoot as in InvalidateParentMeasureDirtyPath?
			{
				XamlRoot?.InvalidateArrange();
			}
		}

		public void Measure(Size availableSize)
		{
			if (!_isFrameworkElement)
			{
				return; // Only FrameworkElements are measurable
			}

			// Visibility should not be checked here. Consider the following scenario:
			// 1. A collapsed element is measured before it enters the visual tree
			// 2. Visibility changes to Visible after it enters the visual tree, which will call InvalidateMeasure
			// In this case, we want step 1 to clear the dirty flag.
			// If the flag isn't cleared in step 1, then InvalidateMeasure call in step 2 will do nothing because the
			// element is already dirty, which means the dirtiness isn't propagated up to RootVisual.
			// So, we want to go into DoMeasure, which will clear the flag.
			// Then, DoMeasure is going to early return if Visibility is collapsed.

			if (IsVisualTreeRoot)
			{
				MeasureVisualTreeRoot(availableSize);
			}
			else
			{
				// If possible we avoid the try/finally which might be costly on some platforms
				DoMeasure(availableSize);
			}
		}

		/// <remarks>
		/// This method contains or is called by a try/catch containing method and
		/// can be significantly slower than other methods as a result on WebAssembly.
		/// See https://github.com/dotnet/runtime/issues/56309
		/// </remarks>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void MeasureVisualTreeRoot(Size availableSize)
		{
			try
			{
				_isLayoutingVisualTreeRoot = true;
				DoMeasure(availableSize);
			}
			finally
			{
				_isLayoutingVisualTreeRoot = false;
			}
		}

		/// <remarks>
		/// Isolates the try/finally into its own method so the hot measure path in <c>DoMeasure</c>
		/// stays free of exception handling (an EH-containing method can't be inlined and is slower
		/// on WebAssembly — see https://github.com/dotnet/runtime/issues/56309). The finally is
		/// mandatory: if MeasuringSelf is left set, InvalidateMeasure() permanently no-ops and the
		/// subtree's layout freezes.
		/// </remarks>
		private void MeasureCoreClearingMeasuringSelf(Size availableSize)
		{
			try
			{
				MeasureCore(availableSize);
			}
			finally
			{
				ClearLayoutFlags(LayoutFlag.MeasuringSelf);
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void DoMeasure(Size availableSize)
		{
			var isFirstMeasure = !IsLayoutFlagSet(LayoutFlag.FirstMeasureDone);

			var isDirty =
				isFirstMeasure
				|| (availableSize != m_previousAvailableSize)
				|| IsMeasureDirty
				|| IsMeasureDirtyPathDisabled;

			var isMeasureDirtyPath = IsMeasureDirtyPath;

			if (!isDirty && !isMeasureDirtyPath)
			{
				return; // Nothing to do
			}

			if (isFirstMeasure)
			{
				SetLayoutFlags(LayoutFlag.FirstMeasureDone);
			}

			var remainingTries = MaxLayoutIterations;

			// remember whether we need to set this value back
			var wasInNonClippingTree = IsInNonClippingTree;
			// once entering a tree that is non-clipping, we don't get out of it
			// remember this for down-stream
			IsInNonClippingTree = IsNonClippingSubtree || wasInNonClippingTree;

			var hadWidthConstrainedAncestor = HasWidthConstrainedAncestor;
			if (IsNonClippingSubtree)
			{
				// A nested non-clipping subtree is not bounded by the width of an outer item.
				HasWidthConstrainedAncestor = false;
			}

			while (--remainingTries > 0)
			{
				if (isDirty)
				{
					// We must reset the flag **BEFORE** doing the actual measure, so the elements are able to re-invalidate themselves
					// TODO: This doesn't actually follow WinUI. It looks like in WinUI, the method
					// CUIElement::MeasureInternal is doing SetIsMeasureDirty(FALSE); at the end.
					// If we were able to align this to WinUI, we should remember clearing
					// the flag in the Visibility == Visibility.Collapsed case as well.
					// The Visibility condition is similar to the GetIsLayoutSuspended check in
					// WinUI, which does goto Cleanup and will call SetIsMeasureDirty(FALSE);
					ClearLayoutFlags(LayoutFlag.MeasureDirty | LayoutFlag.MeasureDirtyPath);

					var prevSize = DesiredSize;

					// The dirty flag is explicitly set on this element
#if DEBUG
					try
#endif
					{
						if (this.Visibility == Visibility.Collapsed)
						{
							m_desiredSize = default;
							HasWidthConstrainedAncestor = hadWidthConstrainedAncestor;
							return;
						}

						LayoutMeasureCoreCount++;
						SetLayoutFlags(LayoutFlag.MeasuringSelf);
						MeasureCoreClearingMeasuringSelf(availableSize);
						InvalidateArrange();
					}
#if DEBUG
					catch (Exception ex)
					{
						_log.Error($"Error measuring {this}", ex);
						throw;
					}
					finally
#endif
					{
						m_previousAvailableSize = availableSize;

						// if (!GetIsMeasureDuringArrange() && ! IsSameSize(prevSize, desiredSize) && !bInLayoutTransition)
						if (!IsLayoutFlagSet(LayoutFlag.MeasureDuringArrange) && prevSize != DesiredSize)
						{
							if (GetUIElementAdjustedParentInternal() is { } pParent)
							{
								pParent.OnChildDesiredSizeChanged(this);
							}
						}
					}

					break;
				}

				// isMeasureDirtyPath is always true here
				ClearLayoutFlags(LayoutFlag.MeasureDirtyPath);

				// The dirty flag is set on one of the descendents:
				// it will bypass the current element's MeasureOverride()
				// since it shouldn't produce a different result and it's
				// just a waste of precious CPU time to call it.
				var hadWidthConstraint = HasWidthConstrainedAncestor;
				HasWidthConstrainedAncestor = hadWidthConstraint || (IsInNonClippingTree && HasFiniteMaxWidth());
				foreach (var child in GetChildren())
				{
					if (child is { IsMeasureDirtyOrMeasureDirtyPath: true })
					{
						// If the child is dirty (or is a path to a dirty descendant child),
						// We're remeasuring it.

						var previousDesiredSize = child.DesiredSize;
						child.EnsureLayoutStorage();
						child.Measure(child.m_previousAvailableSize);
						if (child.DesiredSize != previousDesiredSize)
						{
							isDirty = true;
							break;
						}
					}
				}

				HasWidthConstrainedAncestor = hadWidthConstraint;

				if (isDirty)
				{
					continue;
				}

				break;
			}

			IsInNonClippingTree = wasInNonClippingTree;
			HasWidthConstrainedAncestor = hadWidthConstrainedAncestor;
		}

		// Uno specific: feeds HasWidthConstrainedAncestor, WinUI has no equivalent.
		private protected virtual bool HasFiniteMaxWidth() => false;

		internal virtual void MeasureCore(Size availableSize)
		{
			throw new NotSupportedException("UIElement doesn't implement MeasureCore. Inherit from FrameworkElement, which properly implements MeasureCore.");
		}

		internal bool ShouldApplyLayoutClipAsAncestorClip()
		{
			return this is Panel; // Restrict to Panels, to limit app-compat risk
								  //&& !GetIsScrollViewerHeader(); // Special-case:  ScrollViewer Headers, which can zoom, must scale the LayoutClip too
		}


		public void Arrange(Rect finalRect)
		{
			if (!_isFrameworkElement)
			{
				return;
			}

			var firstArrangeDone = IsFirstArrangeDone;

			if (Visibility == Visibility.Collapsed)
			{
				m_finalRect = finalRect;
				HideVisual();
				ClearLayoutFlags(LayoutFlag.ArrangeDirty | LayoutFlag.ArrangeDirtyPath);
				return;
			}

			if (firstArrangeDone && !IsArrangeDirtyOrArrangeDirtyPath && finalRect == m_finalRect)
			{
				ClearLayoutFlags(LayoutFlag.ArrangeDirty | LayoutFlag.ArrangeDirtyPath);
				return; // Calling Arrange would be a waste of CPU time here.
			}

			if (IsVisualTreeRoot)
			{
				ArrangeVisualTreeRoot(finalRect);
			}
			else
			{
				// If possible we avoid the try/finally which might be costly on some platforms
				DoArrange(finalRect);
			}
		}

		/// <remarks>
		/// This method contains or is called by a try/catch containing method and can be significantly slower than other methods as a result on WebAssembly.
		/// See https://github.com/dotnet/runtime/issues/56309
		/// </remarks>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void ArrangeVisualTreeRoot(Rect finalRect)
		{
			try
			{
				_isLayoutingVisualTreeRoot = true;
				DoArrange(finalRect);
			}
			finally
			{
				_isLayoutingVisualTreeRoot = false;
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void DoArrange(Rect finalRect)
		{
			var isFirstArrange = !IsLayoutFlagSet(LayoutFlag.FirstArrangeDone);

			var isDirty =
				isFirstArrange
				|| IsArrangeDirty
				|| finalRect != m_finalRect;

			if (!isDirty && !IsArrangeDirtyPath)
			{
				return; // Nothing do to
			}

			if (GetUseLayoutRounding())
			{
				finalRect.X = LayoutRound(finalRect.X);
				finalRect.Y = LayoutRound(finalRect.Y);
				finalRect.Width = LayoutRound(finalRect.Width);
				finalRect.Height = LayoutRound(finalRect.Height);
			}

			var remainingTries = MaxLayoutIterations;

			while (--remainingTries > 0)
			{
				if (IsMeasureDirtyOrMeasureDirtyPath)
				{
					// Uno doc: in WinUI, the flag is only set and reset if IsMeasureDirty, not IsMeasureDirtyOrMeasureDirtyPath
					SetLayoutFlags(LayoutFlag.MeasureDuringArrange);
					DoMeasure(m_previousAvailableSize);
					ClearLayoutFlags(LayoutFlag.MeasureDuringArrange);
				}

				if (isDirty)
				{
					ShowVisual();

					// We must store the updated slot before natively arranging the element,
					// so the updated value can be read by indirect code that is being invoked on arrange.
					// For instance, the EffectiveViewPort computation reads that value to detect slot changes (cf. PropagateEffectiveViewportChange)
					m_finalRect = finalRect;

					// We must reset the flag **BEFORE** doing the actual arrange, so the elements are able to re-invalidate themselves
					ClearLayoutFlags(LayoutFlag.ArrangeDirty | LayoutFlag.ArrangeDirtyPath);

					LayoutArrangeCoreCount++;
					ArrangeCore(finalRect);

					// WinUI calls InvalidateViewport() here (CUIElement::ArrangeInternal) and walks it after layout.
					// Uno propagates eagerly, so it must run after ArrangeCore has set the new layout slot.
					OnViewportUpdated();

					SetLayoutFlags(LayoutFlag.FirstArrangeDone);

					break;
				}
				else if (IsArrangeDirtyPath)
				{
					ClearLayoutFlags(LayoutFlag.ArrangeDirtyPath);

					foreach (var child in GetChildren())
					{
						if (child is { IsArrangeDirtyOrArrangeDirtyPath: true })
						{
							var previousRenderSize = child.RenderSize;
							child.Arrange(child.m_finalRect);

							if (child.RenderSize != previousRenderSize)
							{
								isDirty = true;
								break;
							}
						}
					}

					if (!isDirty)
					{
						break;
					}
				}
				else
				{
					break;
				}
			}

		}

		partial void HideVisual();
		partial void ShowVisual();

		internal virtual void ArrangeCore(Rect finalRect)
		{
			throw new NotSupportedException("UIElement doesn't implement ArrangeCore. Inherit from FrameworkElement, which properly implements ArrangeCore.");
		}
	}
}
