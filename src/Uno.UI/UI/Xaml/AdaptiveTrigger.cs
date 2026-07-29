using System;
using System.ComponentModel;
using Uno.Disposables;
using Uno.Foundation.Logging;
using Uno.UI.Helpers.Boxes;
using Windows.Foundation;

using WindowSizeChangedEventArgs = Microsoft.UI.Xaml.WindowSizeChangedEventArgs;

namespace Microsoft.UI.Xaml
{
	public partial class AdaptiveTrigger : StateTriggerBase
	{
		private readonly SerialDisposable _sizeChangedSubscription = new SerialDisposable();

		private static Size? _windowSizeOverride;

		// Raised when a window-size override set through SetWindowSizeOverride (global or ALC-scoped)
		// changes, so every live AdaptiveTrigger re-evaluates its active state (the same role
		// XamlRoot.Changed plays).
		private static event EventHandler WindowSizeOverrideChanged;

		public AdaptiveTrigger()
		{
		}

		public XamlRoot XamlRoot => XamlRoot.GetForElement(this);

		/// <summary>
		/// Overrides the size that every <see cref="AdaptiveTrigger"/> uses to evaluate its active state,
		/// instead of the hosting window's <see cref="Microsoft.UI.Xaml.XamlRoot"/> bounds. Passing
		/// <c>null</c> reverts to the default behavior (the window bounds).
		/// </summary>
		/// <remarks>
		/// This is an Uno-specific host-extensibility hook with no WinUI equivalent. It mirrors the Uno
		/// Toolkit's <c>ResponsiveHelper.SetOverrideSizeProvider</c>, so a host that simulates a form factor
		/// by resizing the previewed content — rather than the window — can make platform adaptive triggers
		/// re-evaluate against that simulated size. The override is global, matching the Toolkit's own
		/// global responsive size source. Call it on the UI thread: it synchronously re-evaluates every
		/// live trigger, driving visual-state changes on their owner elements.
		/// </remarks>
		/// <param name="size">The simulated window size, or <c>null</c> to clear the override.</param>
		[EditorBrowsable(EditorBrowsableState.Never)]
		public static void SetWindowSizeOverride(Size? size)
		{
			if (_windowSizeOverride == size)
			{
				return;
			}

			if (typeof(AdaptiveTrigger).Log().IsEnabled(LogLevel.Debug))
			{
				typeof(AdaptiveTrigger).Log().Debug($"Window-size override {(size is { } s ? $"set to {s}" : "cleared")}");
			}

			_windowSizeOverride = size;
			WindowSizeOverrideChanged?.Invoke(null, EventArgs.Empty);
		}

		private void OnXamlRootChanged(object sender, XamlRootChangedEventArgs e) => UpdateState();

		private void OnWindowSizeOverrideChanged(object sender, EventArgs e) => UpdateState();

		private void UpdateState()
		{
			double w, h;
			if (GetEffectiveWindowSizeOverride() is { } overrideSize)
			{
				w = overrideSize.Width;
				h = overrideSize.Height;
			}
			else if (XamlRoot is { } xamlRoot)
			{
				var bounds = xamlRoot.Bounds;
				w = bounds.Width;
				h = bounds.Height;
			}
			else
			{
				return;
			}

			var mw = MinWindowWidth;
			var mh = MinWindowHeight;

			var isActive = w >= mw && h >= mh;

			SetActivePrecedence(isActive ? StateTriggerPrecedence.AdaptiveTrigger : StateTriggerPrecedence.Inactive);
		}

		#region MinWindowHeight DependencyProperty

		public double MinWindowHeight
		{
			get => (double)this.GetValue(MinWindowHeightProperty);
			set => this.SetValue(MinWindowHeightProperty, Boxer.Box(value));
		}

		// Using a DependencyProperty as the backing store for MinWindowHeight.  This enables animation, styling, binding, etc...
		public static DependencyProperty MinWindowHeightProperty { get; } =
			DependencyProperty.Register("MinWindowHeight", typeof(double), typeof(AdaptiveTrigger), new FrameworkPropertyMetadata(-1d, (s, e) => ((AdaptiveTrigger)s)?.OnMinWindowHeightChanged(e)));

		private void OnMinWindowHeightChanged(DependencyPropertyChangedEventArgs e)
		{
			UpdateState();
		}

		#endregion

		#region MinWindowWidth DependencyProperty

		public double MinWindowWidth
		{
			get => (double)GetValue(MinWindowWidthProperty);
			set => SetValue(MinWindowWidthProperty, Boxer.Box(value));
		}

		// Using a DependencyProperty as the backing store for MinWindowWidthProperty.  This enables animation, styling, binding, etc...
		public static DependencyProperty MinWindowWidthProperty { get; } =
			DependencyProperty.Register("MinWindowWidthProperty", typeof(double), typeof(AdaptiveTrigger), new FrameworkPropertyMetadata(-1d, (s, e) => ((AdaptiveTrigger)s)?.OnMinWindowWidthChanged(e)));


		private void OnMinWindowWidthChanged(DependencyPropertyChangedEventArgs e)
		{
			UpdateState();
		}

		#endregion

		internal override void OnOwnerChanged()
		{
			base.OnOwnerChanged();

			DetachSizeChanged();
			AttachSizeChanged();
		}

		internal override void OnOwnerElementChanged()
		{
			base.OnOwnerElementChanged();

			DetachSizeChanged();
			AttachSizeChanged();
		}

		internal override void OnOwnerElementLoaded()
		{
			base.OnOwnerElementLoaded();

			AttachSizeChanged();
		}

		internal override void OnOwnerElementUnloaded()
		{
			base.OnOwnerElementUnloaded();

			DetachSizeChanged();
		}

		private void AttachSizeChanged()
		{
			// Every (re-)attach re-resolves the owner ALC: an evaluation while the owner subtree was not
			// yet parented under its guest-typed ancestor may have cached "no ALC".
			_ownerAlcCache = null;

			// Only subscribe while a XamlRoot exists (the trigger is in a live tree): subscribing the static
			// override event any earlier would root never-loaded triggers for the process lifetime.
			if (XamlRoot is { } xamlRoot)
			{
				xamlRoot.Changed += OnXamlRootChanged;
				WindowSizeOverrideChanged += OnWindowSizeOverrideChanged;

				UpdateState();

				_sizeChangedSubscription.Disposable = Disposable.Create(() =>
				{
					xamlRoot.Changed -= OnXamlRootChanged;
					WindowSizeOverrideChanged -= OnWindowSizeOverrideChanged;
				});
			}
		}

		private void DetachSizeChanged()
		{
			// Re-parenting (owner/element change) can move the trigger across an ALC boundary.
			_ownerAlcCache = null;
			_sizeChangedSubscription.Disposable = null;
		}
	}
}
