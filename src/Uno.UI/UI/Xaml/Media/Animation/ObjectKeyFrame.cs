using System;
using System.Collections.Generic;
using System.Text;
using Uno.UI.DataBinding;

namespace Microsoft.UI.Xaml.Media.Animation
{
	public partial class ObjectKeyFrame : DependencyObject, IKeyFrame
	{
		protected ObjectKeyFrame()
		{
			IsAutoPropertyInheritanceEnabled = false;
			InitializeBinder();
		}

		#region KeyTime Dependency Property
		public KeyTime KeyTime
		{
			get => (KeyTime)this.GetValue(KeyTimeProperty);
			set => this.SetValue(KeyTimeProperty, value);
		}

		public static DependencyProperty KeyTimeProperty { get; } =
			DependencyProperty.Register("KeyTime", typeof(KeyTime), typeof(ObjectKeyFrame), new FrameworkPropertyMetadata(default(KeyTime)));
		#endregion

		#region Value Dependency Property
		public object Value
		{
			get => (object)this.GetValue(ValueProperty);
			set => this.SetValue(ValueProperty, value);
		}

		public static DependencyProperty ValueProperty { get; } =
			DependencyProperty.Register("Value", typeof(object), typeof(ObjectKeyFrame), new FrameworkPropertyMetadata(null));
		#endregion

		float IKeyFrame.Percent { get; set; }

		// Object values can't be interpolated: every object key frame is discrete.
		internal virtual bool IsDiscrete => true;

		bool IKeyFrame.IsDiscrete => IsDiscrete;

		internal virtual float GetEffectiveProgress(float progress) => 0;

		float IKeyFrame.GetEffectiveProgress(float progress) => GetEffectiveProgress(progress);

		/// <summary>The type of the animated property, known once the animation begins.</summary>
		internal Type TargetType { get; set; }

		private object _convertedSource;
		private Type _convertedType;
		private object _convertedValue;

		// The value may be text from markup. It is converted once: the time manager reads it on every tick, and a brush
		// must stay the same instance.
		object IKeyFrame.GetValue()
		{
			var value = Value;
			if (TargetType is null)
			{
				return value;
			}

			if (value is not (string or ValueType))
			{
				// An object can change, such as a brush that provides a color.
				return BindingPropertyHelper.Convert(TargetType, value);
			}

			if (!ReferenceEquals(_convertedSource, value) || _convertedType != TargetType)
			{
				_convertedValue = BindingPropertyHelper.Convert(TargetType, value);
				_convertedSource = value;
				_convertedType = TargetType;
			}

			return _convertedValue;
		}
	}
}
