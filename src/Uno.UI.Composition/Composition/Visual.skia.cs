#nullable enable
//#define TRACE_COMPOSITION

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Text;
using Windows.Foundation;
using Uno.Extensions;
using Uno.Helpers;
using Uno.UI.Composition;
using Uno.UI.Composition.Composition;
using Uno.UI.Composition.Drawing;


namespace Microsoft.UI.Composition;

public partial class Visual : global::Microsoft.UI.Composition.CompositionObject
{
	// Scratch list used only inside the analytic-shadow silhouette walker. Each visit calls
	// TryAddShadowPaths into this list, drains it, and Clear()s before recursing into children, so a
	// single static instance is safe.
	private static readonly List<(IGeometry path, float alpha)> _spareShadowContributions = new();

	private static readonly IPrivateSessionFactory _factory = new PaintingSession.SessionFactory();
	private static readonly List<Visual> s_emptyList = new List<Visual>();

	internal static bool EnablePictureCollapsingOptimization { get; set; } = true;
	internal static int PictureCollapsingOptimizationFrameThreshold { get; set; } = 50;
	internal static int PictureCollapsingOptimizationVisualCountThreshold { get; set; } = 100;

	/// <summary>Test seam: forces the command-list retained fallback even when the backend has native retention.</summary>
	internal static bool ForceFallbackRetainedRendering { get; set; }

	// Retention is always available: the registered backend's native recorder, or the neutral command-list
	// fallback (also forced by the ForceFallbackRetainedRendering test seam). Replay is on the IRenderRecord
	// (data.Replay(session)); a native recording only replays into its own backend's session, the command-list
	// fallback into any.
	// The visual's own target supplies the backend: with two windows open the process-wide factory holds
	// whichever registered last, so one window would record through the other's device.
	// The backend comes from the session being painted into, not from the visual: a subtree can legitimately be
	// rendered while detached from any window (offscreen capture, damage tests), and the session is the only
	// thing that knows which device the result is destined for.
	private static ICommandRecorder CreateRecording(IDrawingFactory renderer)
		=> ForceFallbackRetainedRendering ? new CommandListRecorder(renderer) : renderer.CreateRecording();

	private bool _enablePictureCollapsingOptimization;
	private int _pictureCollapsingOptimizationFrameThreshold;
	private int _pictureCollapsingOptimizationVisualCountThreshold;

	private CompositionClip? _clip;
	private CompositionClip? _transitionClip;
	private Vector2 _anchorPoint;
	private Vector2 _scrollTranslation;
	private CompositionBackfaceVisibility _backfaceVisibility;
	private CompositionBorderMode _borderMode;
	private int _zIndex;
	private bool _isDrawnLast;
	private (Matrix4x4 matrix, Matrix4x4 localMatrix) _totalMatrix = (Matrix4x4.Identity, Matrix4x4.Identity);
	// Scratch stack for the iterative matrix walks, which only run on the UI thread. Rented and returned so a
	// reentrant walk gets its own.
	private static Stack<Visual>? _visualStackCache;
	// One unusually deep walk must not pin its large array for the life of the app.
	private const int MaxCachedVisualStackCapacity = 1024;
	// Opaque per-visual retained state owned by the rendering backend (Skia: an SKPicture). _content is
	// this visual's own painted content; _childrenContent is a collapsed subtree cache.
	private IRenderRecord? _content;
	// Recordings bake in the opacity they were made at; a visual surface draws its source at another one.
	private float _contentOpacity;
	private float _childrenContentOpacity;

	/// <summary>This visual's own recorded content, so tests can tell a re-record from a replay.</summary>
	internal IRenderRecord? RecordedContentForTesting => _content;

	/// <summary>The cached picture this visual's subtree is replayed from instead of being walked, if collapsed.</summary>
	internal IRenderRecord? ChildrenContentForTesting => _childrenContent;

	/// <summary>The subtree recording the non-analytic drop-shadow fallback replays, if this visual took that path.</summary>
	internal IRenderRecord? ShadowFallbackContentForTesting => _shadowFallbackContent;
	private IRenderRecord? _childrenContent;
	// Placement bookkeeping for _childrenContent: the recording is local-space and survives ancestor moves,
	// but a replay under a changed matrix must still damage the screen area the subtree left and now covers
	// (the children aren't visited on the replay path, so they can't contribute their per-visual move damage).
	private Matrix4x4 _childrenContentMatrix;
	private Rect _childrenContentDamageRect;
	private bool _hasChildrenContentDamageRect;
	// Cached subtree recording for the non-analytic drop-shadow fallback (recorded in this visual's local space,
	// so ancestor moves — e.g. scrolling — keep it valid; invalidated like _childrenContent plus own PaintDirty).
	private IRenderRecord? _shadowFallbackContent;
	private float _shadowFallbackOpacity;
	private Matrix4x4 _shadowFallbackMatrix;
	private bool _hasShadowFallbackDamageRect;
	private Rect _shadowFallbackDamageRect;
	// Cached analytic-shadow silhouette walk result (regions are in this visual's local space, so ancestor moves
	// keep them valid). The walk does per-visual geometry booleans over the whole subtree — far too expensive to
	// redo every frame for every shadowed item in a scrolling list. Same invalidation gates as the fallback cache.
	private ShadowPathAccumulator? _analyticShadowCache;
	private bool _hasAnalyticShadowVerdict;
	private bool _analyticShadowFailed;
	private bool _shadowSubtreeChangedThisFrame;
	private int _framesSinceSubtreeNotChanged;

	// Raised when this visual's own Clip/LayoutClip changes, and carried down the render walk so
	// descendants report damage for the region the clip revealed or hid. Cleared once consumed by Render.
	private bool _clipChangedSincePaint;

	/// <summary>
	/// ContainerVisual.LayoutClip is declared in a partial that isn't compiled for every target, so the
	/// clip-change hook in Visual.OnPropertyChangedCore matches it by name.
	/// </summary>
	private const string LayoutClipPropertyName = "LayoutClip";

	private VisualFlags _flags = VisualFlags.MatrixDirty | VisualFlags.PaintDirty | VisualFlags.ChildrenSKPictureInvalid;

	private const int SK_MaxS32FitsInFloat = 2147483520;
	// Skia uses SafeEdge = SK_MaxS32FitsInFloat / 2 - 1, but that causes clipping bounds issues in SKCanvasElement when used with LottieVisualSourceBase
	private const int SafeEdge = SK_MaxS32FitsInFloat / 4 - 1;
	// if we use float.Min/MaxValue, weird overflows happen and clipping breaks badly.
	// https://github.com/mono/skia/blob/927041a58f130e0dd0562ba86cb4170989ad39e9/src/core/SkRecorder.cpp#L79
	// https://github.com/mono/skia/blob/927041a58f130e0dd0562ba86cb4170989ad39e9/src/core/SkRectPriv.h#L38
	internal static Rect InfiniteClipRect { get; } = new(-SafeEdge, -SafeEdge, SafeEdge * 2d, SafeEdge * 2d);

	internal bool IsNativeHostVisual => (_flags & VisualFlags.IsNativeHostVisualSet) != 0 ? (_flags & VisualFlags.IsNativeHostVisual) != 0 : (_flags & VisualFlags.IsNativeHostVisualInherited) != 0;

	/// <summary>A visual is a NativeHost visual if it's directly set by SetAsNativeHostVisual or is a child of a NativeHost visual</summary>
	/// <remarks>call with a null <paramref name="isNativeHostVisual"/> to unset.</remarks>
	internal void SetAsNativeHostVisual(bool? isNativeHostVisual) => SetAsNativeHostVisual(isNativeHostVisual, false);
	private void SetAsNativeHostVisual(bool? isNativeHostVisual, bool inherited)
	{
		Debug.Assert(!inherited || isNativeHostVisual is { }, "Only non-null values should be inherited.");
		var oldValue = IsNativeHostVisual;

		if (inherited)
		{
			_flags |= (isNativeHostVisual!.Value ? VisualFlags.IsNativeHostVisualInherited : 0);
		}
		else if (isNativeHostVisual is { })
		{
			_flags |= VisualFlags.IsNativeHostVisualSet;
			if (isNativeHostVisual.Value)
			{
				_flags |= VisualFlags.IsNativeHostVisual;
			}
			else
			{
				_flags &= ~VisualFlags.IsNativeHostVisual;
			}
		}
		else
		{
			_flags &= ~VisualFlags.IsNativeHostVisualSet;
		}

		var newValue = IsNativeHostVisual;
		if (oldValue != newValue)
		{
			foreach (var child in GetChildrenInRenderOrder())
			{
				child.SetAsNativeHostVisual(newValue, true);
			}
		}
	}

	partial void InitializePartial()
	{
		_enablePictureCollapsingOptimization = EnablePictureCollapsingOptimization;
		_pictureCollapsingOptimizationFrameThreshold = PictureCollapsingOptimizationFrameThreshold;
		_pictureCollapsingOptimizationVisualCountThreshold = PictureCollapsingOptimizationVisualCountThreshold;
	}

	/// <summary>
	/// Identifies whether a Visual can paint things. For example, ContainerVisuals don't
	/// paint on their own (even though they might contain other Visuals that do).
	/// This is a temporary optimization to reduce unnecessary SkPicture allocations.
	/// In the future, we should accurately set <see cref="_requiresRepaint"/> to
	/// only be true when we really have something to paint (and that painting needs to be updated).
	/// </summary>
	internal virtual bool CanPaint() => false;

	/// <summary>
	/// Set while the owning element has no layout slot, i.e. it has never been arranged (or was
	/// re-parented and not arranged since). <see cref="ArrangeOffset"/>/<see cref="Size"/> are unset then,
	/// and a visual's content is not bounded by its Size, so painting would draw at the parent's origin,
	/// unclipped. WinUI never renders an element its parent didn't arrange. Defaults to
	/// <see langword="false"/> so visuals created directly through the Composition API (which the layout
	/// system never arranges) keep rendering.
	/// </summary>
	internal bool IsArrangePending
	{
		get => _isArrangePending;
		set
		{
			if (_isArrangePending != value)
			{
				_isArrangePending = value;

				// Mirrors the visibility transitions: the ancestors' cached children pictures must be
				// rebuilt either way (to drop or to re-collect this subtree). Passing includeSelf would
				// stop the walk immediately, since a suppressed visual's own ChildrenSKPictureInvalid is
				// never cleared (Render returns before that).
				InvalidateParentChildrenPicture(includeSelf: false);

				if (CompositionTarget is { } target)
				{
					// Becoming suppressed leaves whatever was painted on screen, so damage it like
					// OnIsVisibleChanged does. The reverse direction self-heals: the visual is walked again
					// with no _lastRenderBounds, which reports it as moved.
					if (value)
					{
						ContributeRemovalDamage(target);
					}

					// This is not a composition property, so nothing requests a frame on our behalf. An
					// arrange landing on the previous offset and size (a re-parented element re-added to the
					// same slot) changes no property at all, so without this the damage above, or the newly
					// unsuppressed subtree, would wait for an unrelated invalidation.
					target.RequestNewFrame();
				}
			}
		}
	}

	private bool _isArrangePending;

	/// <summary>
	/// Nothing this visual or its subtree paints may reach the frame. Kept in one place so the paint
	/// walks below cannot drift apart on which suppression reasons they honor.
	/// </summary>
	private bool IsRenderSuppressed => Opacity == 0f || !IsVisible || IsArrangePending;

	/// <summary>
	/// When true, this visual guarantees that everything <em>it itself</em> paints stays inside
	/// <c>(0, 0, Size.X, Size.Y)</c> in its local coordinates. This is a per-visual guarantee, not a
	/// statement about the subtree — descendants may still paint anywhere. The analytic drop-shadow
	/// walker uses it solely to decide whether <em>this visual's own</em> <c>TryAddShadowPaths</c> call
	/// can be skipped (when Size is inside the opaque silhouette), and does not propagate Size as a clip
	/// to children. Default <c>false</c>: a <see cref="Visual"/> is allowed to paint anywhere in WinUI
	/// semantics, so we don't assume the bounds constrain it. Subclasses that genuinely respect their
	/// Size opt in.
	/// </summary>
	internal virtual bool PaintsWithinOwnSize => false;

	// this is for effect brushes that apply an effect on an already-drawn area, so these need to be painted every frame.
	internal virtual bool RequiresRepaintOnEveryFrame => false;

	/// <returns>true if wasn't dirty</returns>
	internal bool SetMatrixDirty()
	{
		// A change on THIS visual moves it relative to its parent: ancestor shadow silhouettes and ancestor
		// children-picture caches contain that placement and go stale. Descendants reached by the cascade
		// below keep their (local-space) caches — a pure ancestor move (scrolling) re-applies the current
		// matrices on replay, so invalidating them here would discard still-valid recordings every frame.
		InvalidateParentShadowCaches(includeSelf: false);
		InvalidateParentChildrenPicture(false);
		return SetMatrixDirtyFromAncestor();
	}

	/// <summary>Marks the matrix dirty without invalidating shadow or children-picture caches — the variant
	/// the ancestor-move cascade uses, since a pure ancestor move keeps every descendant's local-space cache
	/// valid (see <see cref="SetMatrixDirty"/>).</summary>
	internal bool SetMatrixDirtyFromAncestor()
	{
		// A dirty visual's descendants are already dirty, so the cascade can stop here.
		if (!TryMarkMatrixDirty())
		{
			return false;
		}

		if (this is ContainerVisual { Children.InnerList.Count: > 0 } container)
		{
			MarkDescendantMatricesDirty(container);
		}

		return true;
	}

	private bool IsMatrixDirty => (_flags & VisualFlags.MatrixDirty) != 0;

	private bool TryMarkMatrixDirty()
	{
		if (IsMatrixDirty)
		{
			return false;
		}

		_flags |= VisualFlags.MatrixDirty;
		return true;
	}

	// A loop rather than recursion, for the same stack budget as UpdateDirtyAncestorChain. Only a visual with
	// several non-leaf children needs the stack: leaves are done once marked, and a single branch is followed directly.
	private static void MarkDescendantMatricesDirty(ContainerVisual root)
	{
		Stack<Visual>? pending = null;
		var current = root;
		while (current is not null)
		{
			ContainerVisual? next = null;

			// InnerList avoids boxing the enumerator: VisualCollection.GetEnumerator returns IEnumerator<Visual> to match WinUI.
			foreach (var child in current.Children.InnerList)
			{
				if (child.TryMarkMatrixDirty() && child is ContainerVisual { Children.InnerList.Count: > 0 } container)
				{
					if (next is null)
					{
						next = container;
					}
					else
					{
						pending ??= RentVisualStack();
						pending.Push(container);
					}
				}
			}

			if (next is null && pending is not null && pending.TryPop(out var visual))
			{
				next = (ContainerVisual)visual;
			}

			current = next;
		}

		if (pending is not null)
		{
			ReturnVisualStack(pending);
		}
	}

	private static Stack<Visual> RentVisualStack()
	{
		var stack = _visualStackCache ?? new Stack<Visual>();
		_visualStackCache = null;
		return stack;
	}

	private static void ReturnVisualStack(Stack<Visual> stack)
	{
		if (stack.Capacity <= MaxCachedVisualStackCapacity)
		{
			stack.Clear();
			_visualStackCache = stack;
		}
	}

	/// <summary>
	/// This is the final transformation matrix from the origin to this Visual.
	/// </summary>
#if DEBUG
	[DebuggerDisplay("{TotalMatrixString}")]
#endif
	internal Matrix4x4 TotalMatrix
	{
		get
		{
			if (IsMatrixDirty)
			{
				if (Parent is { IsMatrixDirty: true })
				{
					UpdateDirtyAncestorChain();
				}
				else
				{
					UpdateTotalMatrix();
				}
			}

			return _totalMatrix.matrix;
		}
	}

	// Each visual needs its parent's up-to-date matrix. Recursing through Parent.TotalMatrix puts one large
	// frame (several Matrix4x4 locals) per dirty ancestor on the WebAssembly interpreter's fixed 1 MB stack,
	// on top of the recursive layout and render walks. So the chain is collected first and updated top-down.
	private void UpdateDirtyAncestorChain()
	{
		var chain = RentVisualStack();
		try
		{
			CollectDirtyAncestors(chain);
			while (chain.TryPop(out var visual))
			{
				visual.UpdateTotalMatrix();
			}
		}
		finally
		{
			ReturnVisualStack(chain);
		}
	}

	// Pushes this visual and its dirty ancestors, nearest first. Dirtiness cascades down the tree, so the
	// dirty ancestors form one unbroken run ending at the first clean one.
	private void CollectDirtyAncestors(Stack<Visual> chain)
	{
		for (Visual? visual = this; visual is { IsMatrixDirty: true }; visual = visual.Parent)
		{
			chain.Push(visual);
		}
	}

	private void UpdateTotalMatrix()
	{
		// Due to the layout of the matrices and how they're multiplied, a scaling transform followed by a
		// translating transform will actually scale the translation. i.e.
		// MatrixThatTranslatesBy50 * MatrixThatScalesBy2 = MatrixThatScalesBy2ThenTranslatesBy100
		// This contradicts the traditional linear algebraic definitions, but works out in practice (e.g.
		// if the canvas is scaled very early, you want all the offsets to scale with it)
		// https://learn.microsoft.com/en-us/xamarin/xamarin-forms/user-interface/graphics/skiasharp/transforms/matrix
		_flags &= ~VisualFlags.MatrixDirty;

		var localMatrix = Matrix4x4.Identity;

		// Start out with the final matrix of the parent, which callers have already brought up to date.
		var matrix = Parent?.TotalMatrix ?? Matrix4x4.Identity;

		// Set the position of the visual on the canvas (i.e. change coordinates system to the "XAML element" one)
		var offsetMatrix = GetOffsetMatrix();
		if (!offsetMatrix.IsIdentity)
		{
			localMatrix = offsetMatrix;
			matrix = offsetMatrix * matrix;
		}

		// Apply the rending transformation matrix (i.e. change coordinates system to the "rendering" one)
		if (GetTransform() is { IsIdentity: false } transform)
		{
			localMatrix = transform * localMatrix;
			matrix = transform * matrix;
		}

		_totalMatrix = (matrix, localMatrix);
	}

	// TotalMatrix without the parent's: this visual's own transform and position within its parent.
	private protected Matrix4x4 LocalMatrix
	{
		get
		{
			// Reading TotalMatrix recomputes both when dirty.
			_ = TotalMatrix;
			return _totalMatrix.localMatrix;
		}
	}

	private Matrix4x4 GetOffsetMatrix()
	{
		var totalOffset = GetTotalOffset();
		return new Matrix4x4(
			1, 0, 0, 0,
			0, 1, 0, 0,
			0, 0, 1, 0,
			totalOffset.X + ScrollTranslation.X, totalOffset.Y + ScrollTranslation.Y, totalOffset.Z, 1);
	}

	private Matrix4x4 GetTransform()
	{
		var transform = TransformMatrix;

		// As on WinUI, the anchor applies after TransformMatrix but before the scale and rotation.
		if (AnchorPoint != Vector2.Zero)
		{
			var anchor = AnchorPoint * EffectiveSize;
			transform *= Matrix4x4.CreateTranslation(-anchor.X, -anchor.Y, 0);
		}

		var scale = Scale;
		if (scale != Vector3.One)
		{
			transform *= Matrix4x4.CreateScale(scale, CenterPoint);
		}

		var rotation = RotationAngle;
		if (rotation is not 0)
		{
			transform *= Matrix4x4.CreateTranslation(-CenterPoint);
			transform *= Matrix4x4.CreateFromAxisAngle(RotationAxis, rotation);
			transform *= Matrix4x4.CreateTranslation(CenterPoint);
		}

		var orientation = Orientation;
		if (orientation != Quaternion.Identity)
		{
			transform *= Matrix4x4.CreateTranslation(-CenterPoint);
			transform *= Matrix4x4.CreateFromQuaternion(orientation);
			transform *= Matrix4x4.CreateTranslation(CenterPoint);
		}

		return transform;
	}

#if DEBUG
	internal string TotalMatrixString => $"{((_flags & VisualFlags.MatrixDirty) != 0 ? "-dirty-" : "")}{_totalMatrix}";
#endif

	/// <remarks>
	/// This should only be called from <see cref="Compositor.InvalidateRenderPartial"/>
	/// </remarks>
	internal void InvalidatePaint()
	{
		_content?.Dispose();
		_content = null;
		InvalidatePaintedArea();
		_flags |= VisualFlags.PaintDirty;
		InvalidateParentChildrenPicture(false);
		// Own content feeds ancestor silhouettes; own caches are gated on PaintDirty directly.
		InvalidateParentShadowCaches(includeSelf: false);
	}

	/// <summary>
	/// Discards this visual's and its whole subtree's cached recordings, for when the window's backend is replaced
	/// and recordings made for the old one can't be replayed by the new one.
	/// </summary>
	internal void InvalidatePaintRecursive()
	{
		InvalidatePaint();
		foreach (var child in GetChildrenInRenderOrder())
		{
			child.InvalidatePaintRecursive();
		}
	}

	internal void InvalidateSubtreePaint()
	{
		InvalidatePaint();
		foreach (var child in GetChildrenInRenderOrder())
		{
			child.InvalidateSubtreePaint();
		}
	}

	internal void InvalidateParentChildrenPicture(bool includeSelf)
	{
		var parent = includeSelf ? this : Parent;
		while (parent is not null && (parent._flags & VisualFlags.ChildrenSKPictureInvalid) == 0)
		{
			parent._childrenContent?.Dispose();
			parent._childrenContent = null;
			parent._flags |= VisualFlags.ChildrenSKPictureInvalid;
			parent = parent.Parent;
		}
	}

	internal void InvalidateParentShadowCaches(bool includeSelf)
	{
		var parent = includeSelf ? this : Parent;
		while (parent is not null && (parent._flags & VisualFlags.ShadowCacheInvalid) == 0)
		{
			parent._flags |= VisualFlags.ShadowCacheInvalid;
			parent = parent.Parent;
		}
	}

	public CompositionClip? Clip
	{
		get => _clip;
		set => SetProperty(ref _clip, value);
	}

	/// <summary>
	/// The clip of the owning element's TransitionTarget, intersected with <see cref="Clip"/> in local coordinates.
	/// </summary>
	internal CompositionClip? TransitionClip
	{
		get => _transitionClip;
		set => SetProperty(ref _transitionClip, value);
	}

	/// <summary>
	/// The point of this visual that sits at its <see cref="Offset"/>, as a fraction of its size.
	/// </summary>
	public Vector2 AnchorPoint
	{
		get => _anchorPoint;
		set => SetProperty(ref _anchorPoint, value);
	}

	/// <summary>
	/// How far scrolling moves this visual, in pixels, on top of its <see cref="Offset"/>.
	/// </summary>
	internal Vector2 ScrollTranslation
	{
		get => _scrollTranslation;
		set => SetProperty(ref _scrollTranslation, value);
	}

	/// <summary>
	/// How the edges of this visual are drawn. They are always smooth, which is what Soft asks for and Inherit ends up with.
	/// </summary>
	public CompositionBorderMode BorderMode
	{
		get => _borderMode;
		set
		{
			if (value == CompositionBorderMode.Hard)
			{
				// TODO Uno: Draw aliased edges.
				global::Windows.Foundation.Metadata.ApiInformation.TryRaiseNotImplemented("Microsoft.UI.Composition.Visual", "BorderMode.Hard");
			}

			SetEnumProperty(ref _borderMode, value);
		}
	}

	public CompositionBackfaceVisibility BackfaceVisibility
	{
		get => _backfaceVisibility;
		set
		{
			if (_backfaceVisibility != value)
			{
				Compositor.HasHiddenBackfaces |= value == CompositionBackfaceVisibility.Hidden;
				SetEnumProperty(ref _backfaceVisibility, value);

				// Descendants inherit it.
				InvalidateSubtreePaint();
			}
		}
	}

	private bool HidesBackface
	{
		get
		{
			if (!Compositor.HasHiddenBackfaces)
			{
				return false;
			}

			var visual = this;
			while (visual is { _backfaceVisibility: CompositionBackfaceVisibility.Inherit })
			{
				visual = visual.Parent;
			}

			return visual is { _backfaceVisibility: CompositionBackfaceVisibility.Hidden };
		}
	}

	internal int ZIndex
	{
		get => _zIndex;
		set
		{
			if (_zIndex != value)
			{
				SetProperty(ref _zIndex, value);
				if (Parent is ContainerVisual containerVisual)
				{
					containerVisual.IsChildrenRenderOrderDirty = true;
				}
			}
		}
	}

	/// <summary>
	/// Drawn after its siblings, whatever their <see cref="ZIndex"/>, as WinUI draws an element's child visual over its
	/// child elements.
	/// </summary>
	internal bool IsDrawnLast
	{
		get => _isDrawnLast;
		set
		{
			if (_isDrawnLast != value)
			{
				_isDrawnLast = value;
				if (Parent is ContainerVisual containerVisual)
				{
					containerVisual.IsChildrenRenderOrderDirty = true;
				}
			}
		}
	}

	internal ShadowState? ShadowState { get; set; }


	partial void OnOffsetChanged(Vector3 value)
		=> VisualAccessibilityHelper.ExternalOnVisualOffsetOrSizeChanged?.Invoke(this);

	partial void OnArrangeOffsetChanged(Vector3 value)
		=> VisualAccessibilityHelper.ExternalOnVisualOffsetOrSizeChanged?.Invoke(this);

	partial void OnSizeChanged(Vector2 value)
	{
		VisualAccessibilityHelper.ExternalOnVisualOffsetOrSizeChanged?.Invoke(this);
		OnEffectiveSizeChanged();
	}

	/// <summary>
	/// The size this visual renders at: as on WinUI, <see cref="RelativeSizeAdjustment"/> times the parent's rendered
	/// size is added to <see cref="Size"/>, which itself keeps the value that was set.
	/// </summary>
	internal Vector2 EffectiveSize
		=> _relativeSizeAdjustment == Vector2.Zero || Parent is not { } parent
			? Size
			: Size + _relativeSizeAdjustment * parent.EffectiveSize;

	partial void OnRelativeSizeAdjustmentChanged()
		=> OnEffectiveSizeChanged();

	// Children sized or placed relative to this visual follow its rendered size.
	private void OnEffectiveSizeChanged()
	{
		if (this is not ContainerVisual { Children: { Count: > 0 } children })
		{
			return;
		}

		foreach (var child in children)
		{
			var relativeSize = child._relativeSizeAdjustment != Vector2.Zero;
			if (relativeSize || child._relativeOffsetAdjustment != Vector3.Zero)
			{
				Compositor.InvalidateRender(child, translationOnly: !relativeSize);
				if (relativeSize)
				{
					child.OnEffectiveSizeChanged();
				}
			}
		}
	}

	// A RenderTransform on any element, including one pruned from the accessibility tree, moves its descendants on
	// screen. A new translation alone moves them all by the same amount, like an offset does.
	partial void OnTransformMatrixChanged(Matrix4x4 oldValue, Matrix4x4 newValue)
	{
		if (oldValue with { M41 = 0, M42 = 0, M43 = 0 } == newValue with { M41 = 0, M42 = 0, M43 = 0 })
		{
			VisualAccessibilityHelper.ExternalOnVisualOffsetOrSizeChanged?.Invoke(this);
		}
		else
		{
			VisualAccessibilityHelper.ExternalOnVisualTransformChanged?.Invoke(this);
		}
	}

	partial void OnScaleChanged(Vector3 value)
		=> VisualAccessibilityHelper.ExternalOnVisualTransformChanged?.Invoke(this);

	partial void OnOrientationChanged(Quaternion value)
		=> VisualAccessibilityHelper.ExternalOnVisualTransformChanged?.Invoke(this);

	partial void OnRotationAngleChanged(float value)
		=> VisualAccessibilityHelper.ExternalOnVisualTransformChanged?.Invoke(this);

	partial void OnRotationAxisChanged(Vector3 value)
		=> VisualAccessibilityHelper.ExternalOnVisualTransformChanged?.Invoke(this);

	// The center of a scale or rotation only moves the subtree.
	partial void OnCenterPointChanged(Vector3 value)
		=> VisualAccessibilityHelper.ExternalOnVisualOffsetOrSizeChanged?.Invoke(this);

	partial void OnIsVisibleChanged(bool value)
	{
		VisualAccessibilityHelper.ExternalOnVisualOffsetOrSizeChanged?.Invoke(this);

		if (!value && CompositionTarget is { } target)
		{
			ContributeRemovalDamage(target);
		}
	}

	/// <summary>
	/// Render a visual as if it's the root visual.
	/// </summary>
	/// <param name="canvas">The canvas on which this visual should be rendered.</param>
	/// <param name="offsetOverride">The offset (from the origin) to render the Visual at. If null, the offset properties on the Visual like <see cref="Offset"/> and <see cref="ScrollTranslation"/> are used.</param>
	internal void RenderRootVisual(IDrawingSession drawingSession, Vector2? offsetOverride, DamageRegion? damage = null)
	{
		if (IsRenderSuppressed)
		{
			return;
		}

		// The walk concatenates each visual's own transform, so it starts from wherever the canvas already is (e.g. scaled
		// for dpi, or a VisualSurface's transform): there is nothing of the parent's to take back out.
		_factory.CreateInstance(this, drawingSession, opacity: 1.0f, damage, out var session);

		using (session)
		{
			if (offsetOverride is { } offset)
			{
				drawingSession.Concat(GetOffsetOverrideTranslation(offset));
			}

			// Live (non-recorded) walk: leaf culling is armed and narrows at each rect-shaped clip below.
			Render(session, applyChildOptimization: true, cullRect: InfiniteClipRect, inheritedClipBounds: InfiniteClipRect);
		}
	}

	// A visual surface draws its source in the source's own space: as on WinUI, the source visual's own opacity, offset
	// and transform don't apply, while its clip and everything below it do.
	internal void RenderAsSurfaceSource(IDrawingSession drawingSession, Vector2 sourceOffset)
	{
		_factory.CreateInstance(this, drawingSession, opacity: 1.0f, damage: null, out var session);

		using (session)
		{
			if (sourceOffset != Vector2.Zero)
			{
				drawingSession.Concat(Matrix4x4.CreateTranslation(-sourceOffset.X, -sourceOffset.Y, 0));
			}

			Render(session, applyChildOptimization: true, cullRect: InfiniteClipRect, inheritedClipBounds: InfiniteClipRect, isSurfaceSource: true);
		}
	}

	private Matrix4x4 GetOffsetOverrideTranslation(Vector2 offset)
	{
		var totalOffset = GetTotalOffset();
		var translation = Matrix4x4.Identity with { M41 = -(offset.X + totalOffset.X + ScrollTranslation.X), M42 = -(offset.Y + totalOffset.Y + ScrollTranslation.Y) };
		if (Parent is not { } parent)
		{
			return translation;
		}

		// The translation acts in the parent's space, so it is conjugated by the parent's transform. One that flattens Z
		// has no inverse, but with Z kept apart from X, Y and W the result doesn't depend on M33.
		var parentMatrix = parent.TotalMatrix;
		if (!Matrix4x4.Invert(parentMatrix, out var invertedParent))
		{
			parentMatrix = parentMatrix with { M13 = 0, M23 = 0, M43 = 0, M31 = 0, M32 = 0, M34 = 0, M33 = 1 };
			if (!Matrix4x4.Invert(parentMatrix, out invertedParent))
			{
				// The parent collapses its plane onto a line, so what it draws has no area to misplace.
				return translation;
			}
		}

		return parentMatrix * translation * invertedParent;
	}

	/// <summary>
	/// Position a sub visual on the canvas and draw its content.
	/// </summary>
	/// <param name="parentSession">The drawing session of the <see cref="Parent"/> visual.</param>
	/// <param name="cullRect">Root-space AABB of the ancestors' rect-shaped clips; a leaf provably outside it is
	/// skipped. <c>default</c> (empty) disables culling — recordings must contain the full subtree, since they are
	/// replayed under other transforms later (e.g. after a scroll).</param>
	private void Render(in PaintingSession parentSession, bool applyChildOptimization = true, Rect cullRect = default, bool ancestorClipChanged = false, Rect inheritedClipBounds = default, bool isSurfaceSource = false)
	{
#if TRACE_COMPOSITION
		var indent = int.TryParse(Comment?.Split(new char[] { '-' }, 2, StringSplitOptions.TrimEntries).FirstOrDefault(), out var depth)
			? new string(' ', depth * 2)
			: string.Empty;
		global::System.Diagnostics.Debug.WriteLine($"{indent}{Comment} (Opacity:{parentSession.Opacity:F2}x{Opacity:F2} | IsVisible:{IsVisible})");
#endif

		if (isSurfaceSource ? !IsVisible || IsArrangePending : IsRenderSuppressed)
		{
			// Became non-rendering (hidden or fully transparent) while it painted last frame: damage the area it
			// used to occupy so the partial-repaint path clears it instead of leaving a stale ghost.
			if (_hasLastRenderBounds)
			{
				parentSession.Damage?.UnionRect(_lastRenderBounds);
				_hasLastRenderBounds = false;
			}
			return;
		}

		// The clip in effect for this visual's own content, in root coordinates: the parent's, narrowed by this
		// visual's own rect-shaped clip. Computed once here and threaded to the children, so each visual pays
		// O(1) instead of walking its whole ancestor chain.
		var clipBounds = NarrowClipBounds(inheritedClipBounds);

		// Leaf culling: a childless, size-bounded visual entirely outside the ancestors' clips renders nothing —
		// skip its session/damage/replay work (dominant in long flat lists where most items sit outside the
		// scroll viewport). Same transition handling as the hidden path above.
		if (!IsRectEmpty(cullRect) && IsCulledBy(cullRect))
		{
			if (_hasLastRenderBounds)
			{
				parentSession.Damage?.UnionRect(_lastRenderBounds);
				_hasLastRenderBounds = false;
			}
			return;
		}

		// A clip change alters what this subtree contributes to the frame without touching any descendant's
		// content or transform, so the signal has to reach them: it is raised where the clip is mutated and
		// carried down this walk. Consumed here so it is reported exactly once.
		var clipChanged = ancestorClipChanged || _clipChangedSincePaint;
		_clipChangedSincePaint = false;

		if ((_flags & VisualFlags.ChildrenSKPictureInvalid) == 0)
		{
			_framesSinceSubtreeNotChanged++;
			_subtreeChangedThisFrame = false;
		}
		else
		{
			_framesSinceSubtreeNotChanged = 0;
			_flags &= ~VisualFlags.ChildrenSKPictureInvalid;
			// A descendant changed this frame; a drop shadow cast by this visual must re-damage its silhouette.
			_subtreeChangedThisFrame = true;
		}
		// Content/internal-layout change signal for the shadow caches — deliberately NOT raised by a pure
		// ancestor move (scrolling), which keeps the local-space silhouette walk result valid.
		_shadowSubtreeChangedThisFrame = (_flags & VisualFlags.ShadowCacheInvalid) != 0;
		_flags &= ~VisualFlags.ShadowCacheInvalid;

		CreateLocalSession(in parentSession, out var session, isSurfaceSource);

		using (session)
		{
			ApplyPrePaintingClipping(session.Session);

			if (ShadowState is null || TryRenderAnalyticShadow(session.Session, ShadowState))
			{
				if (_shadowFallbackContent is not null)
				{
					_shadowFallbackContent.Dispose();
					_shadowFallbackContent = null;
				}
				PaintStep(this, session, clipChanged, clipBounds);
				PostPaintingClipStep(this, in session);
				RenderChildrenStep(this, session, applyChildOptimization, cullRect, clipChanged, clipBounds);
			}
			else
			{
				// Non-analytic fallback: record the subtree once, then replay it twice — first through a
				// drop-shadow-filtered layer (which composites the shadow), then directly (the content on top).
				// The recording is local-space, so it survives ancestor moves (scroll) — re-recorded only when the
				// subtree or this visual's own paint changed (a static card costs two replays, not a re-record).
				var renderData = _shadowFallbackContent;
				if (renderData is null || _subtreeChangedThisFrame
					|| (_flags & VisualFlags.PaintDirty) != 0
					|| RequiresRepaintOnEveryFrame
					|| _shadowFallbackOpacity != session.Opacity)
				{
					var recording = CreateRecording(parentSession.Session.Factory);
					_factory.CreateInstance(this, recording, session.Opacity, session.Damage, out var childSession);
					using (childSession)
					{
						PaintStep(this, childSession, clipChanged, clipBounds);
						PostPaintingClipStep(this, in childSession);
						// No culling inside the recording — it survives ancestor moves, so it must be complete.
						RenderChildrenStep(this, childSession, applyChildOptimization, cullRect: default, clipChanged, clipBounds);
					}

					renderData = recording.Finish();
					_shadowFallbackContent?.Dispose();
					// A descendant can invalidate mid-render (see RenderChildrenStep) — don't cache a stale record.
					if ((_flags & VisualFlags.ChildrenSKPictureInvalid) == 0)
					{
						_shadowFallbackContent = renderData;
						_shadowFallbackOpacity = session.Opacity;
					}
					else
					{
						_shadowFallbackContent = null;
					}
				}

				// Replaying under a changed matrix (an ancestor moved, e.g. scrolling): nothing inside the record
				// contributes its move damage, so damage this subtree's effective clip at its previous and current
				// placements instead -- the same compensation the cached children replay makes below.
				if (session.Damage is { } shadowDamage && TotalMatrix != _shadowFallbackMatrix)
				{
					if (_hasShadowFallbackDamageRect)
					{
						shadowDamage.UnionRect(_shadowFallbackDamageRect);
					}

					var shadowClip = GetTotalClipPath(skipPostPaintingClipping: false);
					var shadowBounds = shadowClip.IsEmpty ? default : shadowClip.Bounds;
					shadowClip.Release();
					_hasShadowFallbackDamageRect = !IsRectEmpty(shadowBounds);
					if (_hasShadowFallbackDamageRect)
					{
						shadowDamage.UnionRect(shadowBounds);
						_shadowFallbackDamageRect = shadowBounds;
					}

					_shadowFallbackMatrix = TotalMatrix;
				}

				session.Session.SaveLayer(ShadowState.GetShadowFilter(session.Session.Factory));
				renderData.Replay(session.Session);
				session.Session.Restore();

				renderData.Replay(session.Session);
				if (!ReferenceEquals(renderData, _shadowFallbackContent))
				{
					renderData.Dispose();
				}
			}
		}

		static void PaintStep(Visual visual, in PaintingSession session, bool clipChanged, Rect clipBounds)
		{
			// Rendering shouldn't depend on matrix or clip adjustments happening in a visual's Paint. That should
			// be specific to that visual and should not affect the rendering of any other visual.
#if DEBUG
			var saveCount = session.Session.SaveCount;
#endif
			if (visual.HidesBackface)
			{
				// A picture of the ancestors would keep showing the side it was recorded from.
				visual.InvalidateParentChildrenPicture(includeSelf: false);

				if (visual.TotalMatrix.IsFacingAway())
				{
					if (visual._hasLastRenderBounds)
					{
						session.Damage?.UnionRect(visual._lastRenderBounds);
						visual._hasLastRenderBounds = false;
					}

					return;
				}
			}

			if (visual.RequiresRepaintOnEveryFrame)
			{
				visual.InvalidateParentChildrenPicture(includeSelf: false);
				// Repaint-every-frame content (e.g. an effect brush over already-drawn area): paint directly, uncached.
				visual.ContributeDamageOnPaint(contentChanged: true, session.Damage, clipChanged, clipBounds);
				visual.Paint(session);
			}
			else
			{
				var contentChanged = (visual._flags & VisualFlags.PaintDirty) != 0;
				if (contentChanged || visual._contentOpacity != session.Opacity)
				{
					visual._flags &= ~VisualFlags.PaintDirty;
					visual._contentOpacity = session.Opacity;

					var recording = CreateRecording(session.Session.Factory);
					_factory.CreateInstance(visual, recording, session.Opacity, session.Damage, out var recorderSession);
					using (recorderSession)
					{
						// To debug what exactly gets repainted, replace the following line with `Paint(in session);`
						visual.Paint(in recorderSession);
					}

					visual._content?.Dispose();
					visual._content = recording.Finish();
				}

				// Contribute damage whether or not the content was re-recorded: a moved-but-unchanged visual keeps its
				// cached content and own-content path, but its new position still needs to be repainted (and its old one).
				visual.ContributeDamageOnPaint(contentChanged, session.Damage, clipChanged, clipBounds);

				if (visual._content is { } content)
				{
					content.Replay(session.Session);
				}
			}
#if DEBUG
			Debug.Assert(saveCount == session.Session.SaveCount);
#endif
		}

		static void PostPaintingClipStep(Visual visual, in PaintingSession session)
			=> visual.ApplyPostPaintingClipping(session.Session);

		static void RenderChildrenStep(Visual visual, PaintingSession session, bool applyChildOptimization, Rect cullRect, bool clipChanged, Rect clipBounds)
		{
			if (visual._childrenContent is { } childrenContent && visual._childrenContentOpacity == session.Opacity)
			{
				// Replaying under a changed matrix (an ancestor moved, e.g. scrolling): the skipped children
				// can't contribute their move damage, so damage the subtree's effective clip at its previous
				// and current placements instead (both already clipped to the ancestors' viewports).
				if (session.Damage is { } damage && visual.TotalMatrix != visual._childrenContentMatrix)
				{
					if (visual._hasChildrenContentDamageRect)
					{
						damage.UnionRect(visual._childrenContentDamageRect);
					}

					var clip = visual.GetTotalClipPath(skipPostPaintingClipping: false);
					var bounds = clip.IsEmpty ? default : clip.Bounds;
					clip.Release();
					visual._hasChildrenContentDamageRect = !IsRectEmpty(bounds);
					if (visual._hasChildrenContentDamageRect)
					{
						damage.UnionRect(bounds);
						visual._childrenContentDamageRect = bounds;
					}

					visual._childrenContentMatrix = visual.TotalMatrix;
				}

				childrenContent.Replay(session.Session);
			}
			else if (!visual._enablePictureCollapsingOptimization
					 || visual._framesSinceSubtreeNotChanged < visual._pictureCollapsingOptimizationFrameThreshold
					 || !applyChildOptimization
					 || visual.GetSubTreeVisualCount() < visual._pictureCollapsingOptimizationVisualCountThreshold)
			{
				var childCullRect = visual.NarrowCullRect(cullRect);
				foreach (var child in visual.GetChildrenInRenderOrder())
				{
					child.Render(in session, applyChildOptimization, childCullRect, clipChanged, clipBounds);
				}
			}
			else
			{
				var recording = CreateRecording(session.Session.Factory);
				_factory.CreateInstance(visual, recording, session.Opacity, session.Damage, out var childSession);
				using (childSession)
				{
					foreach (var child in visual.GetChildrenInRenderOrder())
					{
						// No culling inside the recording — it survives ancestor moves, so it must be complete.
						child.Render(in childSession, applyChildOptimization: false, ancestorClipChanged: clipChanged, inheritedClipBounds: clipBounds);
					}
				}

				var content = recording.Finish();
				content.Replay(session.Session);

				// The visual can be set on a ChildrenSKPictureInvalid path after the render has started.
				// In such case, we should not cache this content. Not only it is outdated, it will also lead to a corrupted state,
				// where subtree rendering is skipped with the cached content,
				// and its descendant can't invalidate the cached content since they are already on a ChildrenSKPictureInvalid path.
				if ((visual._flags & VisualFlags.ChildrenSKPictureInvalid) == 0)
				{
					visual._childrenContent?.Dispose();
					visual._childrenContent = content;
					visual._childrenContentOpacity = session.Opacity;
					// The record walk just let every child contribute damage at the current placement; seed the
					// replay-move bookkeeping from it so the first moved replay damages this area as "previous".
					visual._childrenContentMatrix = visual.TotalMatrix;
					var clip = visual.GetTotalClipPath(skipPostPaintingClipping: false);
					var bounds = clip.IsEmpty ? default : clip.Bounds;
					clip.Release();
					visual._hasChildrenContentDamageRect = !IsRectEmpty(bounds);
					if (visual._hasChildrenContentDamageRect)
					{
						visual._childrenContentDamageRect = bounds;
					}
				}
				else
				{
					content.Dispose();
				}
			}
		}
	}

	/// <param name="nativeElementRegions">
	/// When not null, receives each native host's own visible area, in the order of <paramref name="nativeVisualsInZOrder"/>:
	/// its clip minus what is painted after it. Unlike the returned union, an element's area doesn't include the area of
	/// another element drawn over it, so a host can mask each element on its own.
	/// </param>
	internal IGeometry GetNativeViewPathAndZOrder(IGeometry clipFromParent, IGeometry clipPath, List<Visual> nativeVisualsInZOrder, List<(Visual Visual, IGeometry Region)>? nativeElementRegions = null)
	{
		if (this is { Opacity: 0 } or { IsVisible: false } || clipFromParent.IsEmpty)
		{
			return clipPath;
		}

		// A 2D matrix cannot carry a projection, so a projective visual's own clip is not mapped at all rather than
		// mapped wrongly -- it simply narrows nothing. The walk still has to continue: bailing out here would stop
		// a native host under a projection from ever being unioned in, and it would vanish altogether.
		var planar = TotalMatrix.IsPlanarAffine();
		var localMatrix = planar ? TotalMatrix.ToMatrix3x2() : Matrix3x2.Identity;
		IGeometry localClip;
		if (planar)
		{
			var ownClip = GetPrePaintingClipping() ?? GeometryFactory.Current.CreateRectangleGeometry(new Rect(0, 0, EffectiveSize.X, EffectiveSize.Y));
			var ownClipInParent = ownClip.Transform(localMatrix);
			ownClip.Release();
			// clipFromParent belongs to the caller, so it is not released here.
			localClip = ownClipInParent.Combine(clipFromParent, GeometryCombineMode.Intersect);
			ownClipInParent.Release();
		}
		else
		{
			// Borrowed from the caller: AddRef so the single Release below is balanced either way.
			clipFromParent.AddRef();
			localClip = clipFromParent;
		}

		if (IsNativeHostVisual)
		{
			clipPath = clipPath.Combine(localClip, GeometryCombineMode.Union);
		}
		else if (CanPaint() && !(HidesBackface && TotalMatrix.IsFacingAway()))
		{
			if (nativeElementRegions is null)
			{
				clipPath = SubtractPaintedArea(clipPath, localClip, planar ? localMatrix : null);
			}
			else
			{
				clipPath = SubtractPaintedAreaFromEach(clipPath, nativeElementRegions, localClip, planar ? localMatrix : null);
			}
		}

		if (IsNativeHostVisual && !localClip.IsEmpty)
		{
			nativeVisualsInZOrder.Add(this);

			if (nativeElementRegions is not null)
			{
				localClip.AddRef();
				nativeElementRegions.Add((this, localClip));
			}
		}

		var childClip = localClip;
		if (planar && GetPostPaintingClipping() is { } postClip)
		{
			var postClipInParent = postClip.Transform(localMatrix);
			postClip.Release();
			childClip = localClip.Combine(postClipInParent, GeometryCombineMode.Intersect);
			postClipInParent.Release();
		}

		foreach (var child in GetChildrenInRenderOrder())
		{
			clipPath = child.GetNativeViewPathAndZOrder(childClip, clipPath, nativeVisualsInZOrder, nativeElementRegions);
		}

		if (!ReferenceEquals(childClip, localClip))
		{
			childClip.Release();
		}

		localClip.Release();
		return clipPath;
	}

	/// <summary>
	/// Cuts what this visual paints out of the native area: the exact painted area when known, otherwise its whole clip.
	/// </summary>
	private IGeometry SubtractPaintedArea(IGeometry clipPath, IGeometry localClip, Matrix3x2? localMatrix)
	{
		// No native area under this visual: nothing to cut, so no geometry worth building.
		if (clipPath.IsEmpty || IsRectEmpty(Intersect(clipPath.Bounds, localClip.Bounds)))
		{
			return clipPath;
		}

		// A shadow paints around the visual's own content, anywhere inside its clip.
		if (ShadowState is not null
			|| localMatrix is not { } matrix
			|| !TryGetNativeClipCut(GeometryFlatteningScale.From(matrix), out var cut))
		{
			return clipPath.Combine(localClip, GeometryCombineMode.Difference);
		}

		if (cut is null)
		{
			return clipPath;
		}

		var cutInParent = cut.Transform(matrix);
		var covered = cutInParent.Combine(localClip, GeometryCombineMode.Intersect);
		cutInParent.Release();

		// A failed boolean also comes back empty, and cutting nothing would let the native element cover this visual.
		if (covered.IsEmpty && IsRectEmpty(Intersect(cut.Bounds.Transform(matrix), localClip.Bounds)) is false)
		{
			covered.Release();
			return clipPath.Combine(localClip, GeometryCombineMode.Difference);
		}

		var result = clipPath.Combine(covered, GeometryCombineMode.Difference);
		covered.Release();
		return result;
	}

	/// <summary>
	/// As <see cref="SubtractPaintedArea"/>, for the union and each native element's own area at once: the painted area
	/// is built once, and only the difference is taken per area.
	/// </summary>
	private IGeometry SubtractPaintedAreaFromEach(IGeometry clipPath, List<(Visual Visual, IGeometry Region)> regions, IGeometry localClip, Matrix3x2? localMatrix)
	{
		// No native area under this visual, in the union or in any element's own area: nothing to cut.
		var localBounds = localClip.Bounds;
		var anyUnder = !IsRectEmpty(Intersect(clipPath.Bounds, localBounds));
		for (var i = 0; !anyUnder && i < regions.Count; i++)
		{
			anyUnder = !IsRectEmpty(Intersect(regions[i].Region.Bounds, localBounds));
		}

		if (!anyUnder)
		{
			return clipPath;
		}

		IGeometry cover;
		var ownsCover = false;
		if (ShadowState is not null
			|| localMatrix is not { } matrix
			|| !TryGetNativeClipCut(GeometryFlatteningScale.From(matrix), out var cut))
		{
			cover = localClip;
		}
		else if (cut is null)
		{
			return clipPath;
		}
		else
		{
			var cutInParent = cut.Transform(matrix);
			var covered = cutInParent.Combine(localClip, GeometryCombineMode.Intersect);
			cutInParent.Release();

			// A failed boolean also comes back empty, and cutting nothing would let the native element cover this visual.
			if (covered.IsEmpty && IsRectEmpty(Intersect(cut.Bounds.Transform(matrix), localClip.Bounds)) is false)
			{
				covered.Release();
				cover = localClip;
			}
			else
			{
				cover = covered;
				ownsCover = true;
			}
		}

		var result = clipPath.Combine(cover, GeometryCombineMode.Difference);
		for (var i = 0; i < regions.Count; i++)
		{
			var (visual, region) = regions[i];
			if (!region.IsEmpty && !IsRectEmpty(Intersect(region.Bounds, cover.Bounds)))
			{
				regions[i] = (visual, region.Combine(cover, GeometryCombineMode.Difference));
				region.Release();
			}
		}

		if (ownsCover)
		{
			cover.Release();
		}

		return result;
	}

	internal IGeometry GetTotalClipPath(bool skipPostPaintingClipping)
	{
		// Root: seed with the unclipped (infinite) region; ancestor clips are intersected into it.
		var dst = Parent is Visual parent
			? parent.GetTotalClipPath(false)
			: GeometryFactory.Current.CreateRectangleGeometry(InfiniteClipRect);

		// Same as above: without a projective transform this visual's own clips cannot be mapped, and reporting
		// no narrowing only ever widens what callers think is visible.
		if (!TotalMatrix.IsPlanarAffine())
		{
			return dst;
		}

		var totalMatrix = TotalMatrix.ToMatrix3x2();
		if (GetPrePaintingClipping() is { } pre)
		{
			// The local clip is in local coordinates. We need to transform it to root coordinates.
			dst = IntersectInto(dst, pre, totalMatrix);
		}

		if (!skipPostPaintingClipping && GetPostPaintingClipping() is { } postClip)
		{
			dst = IntersectInto(dst, postClip, totalMatrix);
		}

		return dst;

		// Every step here mints geometry — the clip, its transform, and the combination — so release them rather
		// than walking the tree leaving three abandoned per level per query.
		static IGeometry IntersectInto(IGeometry dst, IGeometry clip, Matrix3x2 matrix)
		{
			var transformed = clip.Transform(matrix);
			clip.Release();
			return IntersectOwned(dst, transformed);
		}
	}

	/// <summary>
	/// Returns the bounds, in root visual coordinates, of the effective clip applied to this visual's
	/// own content by its ancestors (e.g. a ScrollViewer's viewport clip) and its own <see cref="Clip"/>.
	/// Intersecting an element's bounds with this rect yields what's actually visible, which automation
	/// uses to detect elements clipped entirely out of view (e.g. scrolled outside a ScrollViewer).
	/// </summary>
	internal Rect GetTotalClipRectInRootCoordinates(bool skipPostPaintingClipping = true)
	{
		// skipPostPaintingClipping defaults to true — a visual's own post-painting clip only affects its children,
		// not the visual itself. Ancestor post-painting clips are still applied via the parent recursion.
		var clip = GetTotalClipPath(skipPostPaintingClipping);
		var bounds = clip.Bounds;
		clip.Release();
		return bounds;
	}

	/// <summary>
	/// Draws the content of this visual.
	/// </summary>
	/// <param name="session">The drawing session to use.</param>
	internal virtual void Paint(in PaintingSession session)
	{
	}

	private protected virtual bool TryAddShadowPaths(List<(IGeometry path, float alpha)> output) => !CanPaint();

	// The constant alpha a brush paints with, for the analytic-shadow silhouette: solid colours use their own
	// alpha; a gradient of fully-opaque stops is opaque everywhere inside the geometry. Anything else (image,
	// surface, effect, translucent gradient) can't be reduced to a constant-α path.
	private protected static bool TryGetShadowBrushAlpha(CompositionBrush? brush, out float alpha)
	{
		alpha = 0f;
		while (brush is CompositionBrushWrapper wrapper)
		{
			brush = wrapper.WrappedBrush;
		}
		switch (brush)
		{
			case null:
				return true;
			case CompositionColorBrush color:
				alpha = color.Color.A / 255f;
				return true;
			case CompositionGradientBrush gradient:
				foreach (var stop in gradient.ColorStops)
				{
					if (stop.Color.A != 255)
					{
						return false;
					}
				}
				alpha = gradient.ColorStops.Count > 0 ? 1f : 0f;
				return true;
			default:
				return false;
		}
	}

	private bool TryRenderAnalyticShadow(IDrawingSession session, ShadowState shadow)
	{
		// The walk's result is expressed relative to this visual (toRoot = child.TotalMatrix × our inverse), so
		// it only depends on the subtree's content — ancestor moves (scrolling) keep it valid. Re-walking every
		// frame costs per-visual geometry booleans over the whole subtree, so reuse the last verdict + regions
		// under the same gates as the fallback-recording cache.
		// Ahead of the cache, not inside it: a TransformMatrix change raises no PaintDirty and deliberately keeps
		// this visual's own shadow cache, so a caster animating into a projection would otherwise keep replaying
		// regions walked while it was still affine.
		if (!TotalMatrix.IsPlanarAffine())
		{
			_hasAnalyticShadowVerdict = false;
			return false;
		}

		var cacheValid = _hasAnalyticShadowVerdict && !_shadowSubtreeChangedThisFrame
			&& (_flags & VisualFlags.PaintDirty) == 0
			&& !RequiresRepaintOnEveryFrame;
		if (!cacheValid)
		{
			var rootMatrix = TotalMatrix.ToMatrix3x2();
			if (!Matrix3x2.Invert(rootMatrix, out var inverseRoot))
			{
				_hasAnalyticShadowVerdict = false;
				return false;
			}

			var accumulator = new ShadowPathAccumulator();
			var walkOk = WalkShadowSilhouette(this, this, inverseRoot, ancestorClipInRoot: null, 1f, accumulator);
			// A descendant can invalidate mid-walk-frame (see RenderChildrenStep) — don't cache a stale result.
			if ((_flags & VisualFlags.ShadowCacheInvalid) == 0)
			{
				_analyticShadowCache = walkOk ? accumulator : null;
				_analyticShadowFailed = !walkOk;
				_hasAnalyticShadowVerdict = true;
			}
			else
			{
				_hasAnalyticShadowVerdict = false;
			}
			if (!walkOk)
			{
				return false;
			}
			return RenderAnalyticShadowRegions(session, shadow, accumulator);
		}

		if (_analyticShadowFailed || _analyticShadowCache is null)
		{
			return false;
		}
		return RenderAnalyticShadowRegions(session, shadow, _analyticShadowCache);
	}

	private bool RenderAnalyticShadowRegions(IDrawingSession session, ShadowState shadow, ShadowPathAccumulator accumulator)
	{
		var totalRegions = accumulator.Count;
		if (totalRegions == 0)
		{
			return true; // nothing to cast a shadow from; analytic path succeeded vacuously
		}

		var shadowColor = shadow.Color;

		session.Save();
		session.Translate(shadow.Dx, shadow.Dy);

		if (totalRegions > 1)
		{
			// Isolate accumulation so the additive blend sums region contributions without polluting the
			// canvas behind the shadow.
			session.SaveLayer();
			if (accumulator.OpaqueSilhouette is { } opaque)
			{
				DrawRegionShadow(session, opaque, 1f, shadowColor, shadow.SigmaX, shadow.SigmaY, additive: true);
			}
			foreach (var (path, alpha) in accumulator.Regions)
			{
				DrawRegionShadow(session, path, alpha, shadowColor, shadow.SigmaX, shadow.SigmaY, additive: true);
			}
			session.Restore();
		}
		else
		{
			// avoiding the SaveLayer was measured to be a significant perf win for the common case of a single region
			if (accumulator.OpaqueSilhouette is { } opaque)
			{
				DrawRegionShadow(session, opaque, 1f, shadowColor, shadow.SigmaX, shadow.SigmaY, additive: false);
			}
			else
			{
				var (path, alpha) = accumulator.Regions[0];
				DrawRegionShadow(session, path, alpha, shadowColor, shadow.SigmaX, shadow.SigmaY, additive: false);
			}
		}

		session.Restore();
		return true;

		static void DrawRegionShadow(IDrawingSession session, IGeometry path, float alpha, global::Windows.UI.Color shadowColor, float sigmaX, float sigmaY, bool additive)
		{
			var color = global::Windows.UI.Color.FromArgb((byte)(shadowColor.A * alpha), shadowColor.R, shadowColor.G, shadowColor.B);
			session.DrawShadow(path, color, sigmaX, sigmaY, additive);
		}
	}

	private static bool WalkShadowSilhouette(
		Visual visual,
		Visual shadowRoot,
		Matrix3x2 inverseRootMatrix,
		IGeometry? ancestorClipInRoot,
		float opacityChain,
		ShadowPathAccumulator accumulator)
	{
		var scratch = _spareShadowContributions;
		if (visual.IsRenderSuppressed)
		{
			return true;
		}
		// A self-shadowed descendant renders its own drop shadow; including its silhouette in the ancestor
		// would double-cast.
		if (visual != shadowRoot && visual.ShadowState is not null)
		{
			return true;
		}

		// The root was checked before the walk, but a descendant can carry its own projection, and its silhouette
		// would then be mapped by an affine approximation.
		if (!visual.TotalMatrix.IsPlanarAffine())
		{
			return false;
		}

		var toRoot = visual.TotalMatrix.ToMatrix3x2() * inverseRootMatrix;

		IGeometry? effectiveClip = null;
		if (visual.GetPrePaintingClipping() is { } visualOwnClip)
		{
			effectiveClip = visualOwnClip.Transform(toRoot);
			visualOwnClip.Release();
		}

		// Intersect with the accumulated ancestor clip.
		if (ancestorClipInRoot is not null)
		{
			effectiveClip = effectiveClip is not null
				? effectiveClip.Combine(ancestorClipInRoot, GeometryCombineMode.Intersect)
				: ancestorClipInRoot;
		}

		// Skip optimization (scoped to THIS visual, not the subtree): if the visual's own painting is
		// guaranteed to land inside the opaque silhouette, we can skip its TryAddShadowPaths call.
		// PaintsWithinOwnSize lets Size act as an upper bound on its painting (intersected with the
		// effective clip). When that's not available we fall back to the effective clip itself, which is
		// a sound upper bound when present. Either way, this only short-circuits THIS visual's
		// contribution — children are still walked, because the Size bound is per-visual, not per-subtree.
		var canSkipOwnContribution = false;
		if (visual is { PaintsWithinOwnSize: true, EffectiveSize: { X: > 0, Y: > 0 } size })
		{
			var sizeRect = GeometryFactory.Current.CreateRectangleGeometry(new Rect(0, 0, size.X, size.Y));
			var sizeCandidate = sizeRect.Transform(toRoot);
			sizeRect.Release();
			if (effectiveClip is not null)
			{
				var clipped = sizeCandidate.Combine(effectiveClip, GeometryCombineMode.Intersect);
				sizeCandidate.Release();
				sizeCandidate = clipped;
			}

			canSkipOwnContribution = accumulator.IsFullyCovered(sizeCandidate);
			sizeCandidate.Release();
		}
		else if (effectiveClip is not null)
		{
			canSkipOwnContribution = accumulator.IsFullyCovered(effectiveClip);
		}

		var combinedOpacity = opacityChain * visual.Opacity;

		if (!canSkipOwnContribution)
		{
			// scratch is always empty on entry — the previous visit clears it before recursing.
			if (!visual.TryAddShadowPaths(scratch))
			{
				return false;
			}

			foreach (var (path, alpha) in scratch)
			{
				var transformed = path.Transform(toRoot);

				if (effectiveClip is not null)
				{
					transformed = transformed.Combine(effectiveClip, GeometryCombineMode.Intersect);
					if (!transformed.IsEmpty)
					{
						accumulator.Add(transformed, alpha * combinedOpacity);
					}
				}
				else
				{
					accumulator.Add(transformed, alpha * combinedOpacity);
				}
			}
			scratch.Clear();
		}

		// Apply the post-painting clip to derive the clip for children.
		var childClipInRoot = effectiveClip;
		var postClipLocal = visual.GetPostPaintingClipping();
		if (postClipLocal is not null)
		{
			var postClipInRoot = postClipLocal.Transform(toRoot);
			postClipLocal.Release();
			childClipInRoot = childClipInRoot is not null
				? childClipInRoot.Combine(postClipInRoot, GeometryCombineMode.Intersect)
				: postClipInRoot;
		}

		foreach (var child in visual.GetChildrenInRenderOrder())
		{
			if (!WalkShadowSilhouette(child, shadowRoot, inverseRootMatrix, childClipInRoot, combinedOpacity, accumulator))
			{
				return false;
			}
		}

		return true;
	}

	private Vector3 GetTotalOffset()
	{
		var total = new Vector3(
			Offset.X + ArrangeOffset.X,
			Offset.Y + ArrangeOffset.Y,
			Offset.Z + ArrangeOffset.Z
		);

		if (_relativeOffsetAdjustment != Vector3.Zero && Parent is { } parent)
		{
			var parentSize = parent.EffectiveSize;
			total.X += _relativeOffsetAdjustment.X * parentSize.X;
			total.Y += _relativeOffsetAdjustment.Y * parentSize.Y;
		}

		if (IsTranslationEnabled && Properties.TryGetVector3("Translation", out var translation) == CompositionGetValueStatus.Succeeded)
		{
			// WARNING: DO NOT change this to plain "return Offset + translation;"
			// as this results in very wrong values on Android when debugger is not attached.
			// https://github.com/dotnet/runtime/issues/114094
			return new Vector3(total.X + translation.X, total.Y + translation.Y, total.Z + translation.Z);
		}

		return total;
	}

	/// <summary>
	/// The pre-painting clip (this visual's <see cref="Clip"/>) in local coordinates, or <c>null</c> when
	/// this visual defines no such clip.
	/// </summary>
	// Note: The Clip is applied after the transformation matrix. A non-null Clip whose GetClipPath yields
	// no path still clips everything out (empty geometry) — matching the previous SKPath behaviour.
	/// <summary>This visual's own clipping, as a reference the caller owns and must <see cref="IDrawingResource.Release"/>,
	/// or null when it has none. Release, not Dispose: the reference may be one taken on a cached geometry, whose
	/// creator still holds the Dispose.</summary>
	internal virtual IGeometry? GetPrePaintingClipping()
	{
		var clip = Clip is null
			? null
			: Clip.GetClipPath(this) ?? GeometryFactory.Current.CreateRectangleGeometry(new Rect(0, 0, 0, 0));

		if (_transitionClip is null)
		{
			return clip;
		}

		var transitionClip = _transitionClip.GetClipPath(this) ?? GeometryFactory.Current.CreateRectangleGeometry(new Rect(0, 0, 0, 0));
		return clip is null ? transitionClip : IntersectOwned(clip, transitionClip);
	}

	/// <summary>Intersects two owned clip references, releasing both in favour of the result.</summary>
	private protected static IGeometry IntersectOwned(IGeometry a, IGeometry b)
	{
		var combined = a.Combine(b, GeometryCombineMode.Intersect);
		a.Release();
		b.Release();
		return combined;
	}

	/// <summary>Applies this visual's pre-painting clipping (its <see cref="Clip"/> and any layout/corner clip) to the drawing session.</summary>
	internal virtual void ApplyPrePaintingClipping(IDrawingSession session)
	{
		Clip?.ApplyClip(this, session);
		_transitionClip?.ApplyClip(this, session);
	}

	/// <summary>
	/// True when this visual renders nothing inside <paramref name="cullRect"/> (root-space AABB of the
	/// ancestors' rect-shaped clips) and its whole render step can be skipped. Only childless, size-bounded
	/// visuals qualify: shadows bleed beyond bounds, repaint-every-frame content samples the surface, and
	/// native-host visuals participate in the native-view clip walk.
	/// </summary>
	private bool IsCulledBy(in Rect cullRect)
	{
		if (ShadowState is not null || RequiresRepaintOnEveryFrame || IsNativeHostVisual
			|| GetChildrenInRenderOrder().Count != 0)
		{
			return false;
		}

		if (!CanPaint())
		{
			return true; // childless and paints nothing — nothing to render at all
		}

		if (!PaintsWithinOwnSize)
		{
			return false;
		}

		// Under perspective the footprint is not the affine one, so culling against that approximation would
		// drop content that is actually on screen.
		var size = EffectiveSize;
		if (!new Rect(0, 0, Math.Max(0f, size.X), Math.Max(0f, size.Y)).TryTransformBounds(TotalMatrix, out var bounds))
		{
			return false;
		}

		return IsRectEmpty(Intersect(bounds, cullRect));
	}

	/// <summary>
	/// Intersects <paramref name="cullRect"/> with this visual's rect-shaped clips (in root space) for its
	/// children's culling. Non-rect clips contribute nothing (conservative — the rect only ever narrows).
	/// An empty input means culling is disabled and stays disabled.
	/// </summary>
	private Rect NarrowCullRect(in Rect cullRect)
	{
		if (IsRectEmpty(cullRect) || GetLocalCullClipBounds() is not { } localClip)
		{
			return cullRect;
		}

		if (!localClip.TryTransformBounds(TotalMatrix, out var clipInRoot))
		{
			return cullRect;
		}

		var narrowed = Intersect(cullRect, clipInRoot);
		// Fully clipped-out subtree: an empty rect would read as "culling disabled", so keep a degenerate
		// non-empty rect instead — every size-bounded leaf then tests as outside (still conservative).
		return IsRectEmpty(narrowed) ? new Rect(clipInRoot.X, clipInRoot.Y, 0.001, 0.001) : narrowed;
	}

	/// <summary>The local-space rect bounds of this visual's pre-painting clips when they are rect-shaped
	/// (used only to narrow the culling rect), or <c>null</c> when unknown.</summary>
	private protected virtual Rect? GetLocalCullClipBounds()
	{
		var bounds = Clip?.GetBounds(this);
		if (_transitionClip?.GetBounds(this) is not { } transitionBounds)
		{
			return bounds;
		}

		return bounds is { } b ? Intersect(b, transitionBounds) : transitionBounds;
	}

	/// <summary>This clipping won't affect the visual itself, but its children.</summary>
	/// <summary>Clipping that affects this visual's children but not itself, as a reference the caller owns and
	/// must <see cref="IDrawingResource.Release"/>, or null when it has none.</summary>
	private protected virtual IGeometry? GetPostPaintingClipping() => null;
	/// <summary>Applies the post-painting (children) clipping to the drawing session. Overridable so simple
	/// rect/round-rect clips can use the session's ClipRect/ClipRoundRect fast paths instead of a full path.</summary>
	private protected virtual void ApplyPostPaintingClipping(IDrawingSession session)
	{
		if (GetPostPaintingClipping() is { } postClip)
		{
			session.ClipPath(postClip);
			postClip.Release();
		}
	}

	/// <remarks>You should NOT mutate the list returned by this method.</remarks>
	// NOTE: Returning List<Visual> so that enumerating doesn't cause boxing.
	// This has the side effect of having to return an empty list here.
	// The caller then shouldn't mutate the list, otherwise, things will go wrong badly.
	// An alternative is to return null and check for null on the call sites.
	private protected virtual List<Visual> GetChildrenInRenderOrder() => s_emptyList;

	/// <remarks>You should NOT mutate the list returned by this method.</remarks>
	internal List<Visual> GetChildrenInRenderOrderTestingOnly() => GetChildrenInRenderOrder();

	internal virtual int GetSubTreeVisualCount() => 1;

	/// <summary>
	/// Creates a new <see cref="PaintingSession"/> set up with the local coordinates and opacity.
	/// </summary>
	private void CreateLocalSession(in PaintingSession parentSession, out PaintingSession session, bool isSurfaceSource = false)
	{
		var opacity = Opacity == 1.0f || isSurfaceSource ? parentSession.Opacity : parentSession.Opacity * Opacity;

		// MUX Reference hwwalk.cpp, ShouldOverrideRenderOpacity.
		if (IsHighContrastOpacityOverrideActive && opacity > 0 && opacity < 1.0f)
		{
			opacity = 1.0f;
		}

		_factory.CreateInstance(this, parentSession.Session, opacity, parentSession.Damage, out session);

		// Concatenated onto what the walk has accumulated, so a subtree draws relative to wherever it is drawn, even under
		// a matrix that flattens Z and has no inverse. The session's save undoes it on dispose.
		if (!isSurfaceSource && LocalMatrix is { IsIdentity: false } localMatrix)
		{
			session.Session.Concat(localMatrix);
		}
	}

	internal void PrintSubtree(StringBuilder sb, int indent = 0)
	{
		var indentation = new string(' ', indent * 2);
		sb.Append(indentation);
		sb.Append('[');
		sb.Append(Comment);
		sb.Append("]: ");
		sb.Append("Subtree count: [");
		sb.Append(GetSubTreeVisualCount());
		sb.Append("], flags: [");
		sb.Append(_flags);
		sb.Append("], _totalMatrix: [");
		sb.Append(_totalMatrix.matrix);
		sb.Append(']');
		sb.Append("], _framesSinceSubtreeNotChanged: [");
		sb.Append(_framesSinceSubtreeNotChanged);
		sb.Append(']');
		sb.AppendLine();
		foreach (var child in GetChildrenInRenderOrder())
		{
			child.PrintSubtree(sb, indent + 1);
		}
	}

	[Flags]
	internal enum VisualFlags : byte
	{
		IsNativeHostVisualSet = 1, // Is the IsNativeHostVisual bit valid?
		IsNativeHostVisual = 2,
		IsNativeHostVisualInherited = 4,
		MatrixDirty = 8,
		PaintDirty = 16,
		ChildrenSKPictureInvalid = 32, // some child in the subtree of this visual is dirty.

		// The subtree's CONTENT or internal layout changed, so cached shadow silhouettes/recordings are stale.
		// Unlike ChildrenSKPictureInvalid this is NOT set by the matrix-dirty cascade of a pure ancestor move
		// (e.g. scrolling): shadow caches are local-space, so only relative changes inside the subtree matter.
		ShadowCacheInvalid = 64,
	}
}
