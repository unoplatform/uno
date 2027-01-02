using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml;

[TestClass]
[RunsOnUIThread]
public partial class Given_DependencyProperty
{
	private partial class MyButton : Button
	{
		private static int _value;

		public int P
		{
			get => (int)GetValue(PProperty);
			set => SetValue(PProperty, value);
		}

		public static DependencyProperty PProperty { get; } = DependencyProperty.Register(
			nameof(P),
			typeof(int),
			typeof(MyButton),
			PropertyMetadata.Create(createDefaultValueCallback: CreateDefaultValue));

		private static object CreateDefaultValue() => _value++;
	}

	[TestMethod]
	public void When_Unsubscribe_From_PropertyChanges()
	{
		var element = new UserControl();
		var changedCount = 0;
		var token = element.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => changedCount++);
		element.UnregisterPropertyChangedCallback(UIElement.VisibilityProperty, token);

		element.Visibility = Visibility.Collapsed;

		Assert.AreEqual(0, changedCount);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void When_CreateDefaultValueCallback()
	{
		var myButton = new MyButton();
		Assert.AreEqual(0, myButton.P);
		Assert.AreEqual(1, myButton.P);
		Assert.AreEqual(2, myButton.P);
		Assert.AreEqual(3, myButton.P);
	}

	private partial class DuplicateOwner : Control { }

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23554")]
	[DataRow(false, false)]
	[DataRow(true, true)]
	[DataRow(false, true)]
	[DataRow(true, false)]
	public void When_Registered_Twice_Then_Properties_Are_Independent(bool firstAttached, bool secondAttached)
	{
		var name = $"Duplicate_{firstAttached}_{secondAttached}";
		var secondChangedCount = 0;

		var first = Register(name, typeof(string), new PropertyMetadata("first"), firstAttached);
		var second = Register(name, typeof(string), new PropertyMetadata("second", new PropertyChangedCallback((_, _) => secondChangedCount++)), secondAttached);

		Assert.AreNotSame(first, second);

		var owner = new DuplicateOwner();
		Assert.AreEqual("first", owner.GetValue(first));
		Assert.AreEqual("second", owner.GetValue(second));

		owner.SetValue(first, "changed");
		Assert.AreEqual("changed", owner.GetValue(first));
		Assert.AreEqual("second", owner.GetValue(second));
		Assert.AreEqual(0, secondChangedCount);

		owner.SetValue(second, "changed too");
		Assert.AreEqual("changed", owner.GetValue(first));
		Assert.AreEqual(1, secondChangedCount);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23554")]
	public void When_Registered_Twice_With_Different_Type_Then_Properties_Are_Independent()
	{
		var first = Register("DuplicateType", typeof(string), new PropertyMetadata("first"), attached: false);
		var second = Register("DuplicateType", typeof(int), new PropertyMetadata(42), attached: false);

		var owner = new DuplicateOwner();
		Assert.AreEqual("first", owner.GetValue(first));
		Assert.AreEqual(42, owner.GetValue(second));
	}

	private static DependencyProperty Register(string name, Type propertyType, PropertyMetadata metadata, bool attached)
		=> attached
			? DependencyProperty.RegisterAttached(name, propertyType, typeof(DuplicateOwner), metadata)
			: DependencyProperty.Register(name, propertyType, typeof(DuplicateOwner), metadata);

	private partial class CustomFE : FrameworkElement { }
	private partial class CustomControl : Control { }
	private partial class CustomUserControl : UserControl { }

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void When_IsTabStop()
	{
		var customControl = new CustomControl();
		Assert.IsTrue(customControl.IsTabStop);

		var userControl = new UserControl();
		Assert.IsFalse(userControl.IsTabStop);

		var customUserControl = new CustomUserControl();
		Assert.IsFalse(customUserControl.IsTabStop);

		Assert.IsFalse((bool)Control.IsTabStopProperty.GetMetadata(typeof(UIElement)).DefaultValue);
		Assert.IsFalse((bool)Control.IsTabStopProperty.GetMetadata(typeof(FrameworkElement)).DefaultValue);
		Assert.IsFalse((bool)Control.IsTabStopProperty.GetMetadata(typeof(CustomFE)).DefaultValue);
		Assert.IsTrue((bool)Control.IsTabStopProperty.GetMetadata(typeof(Control)).DefaultValue);
		Assert.IsTrue((bool)Control.IsTabStopProperty.GetMetadata(typeof(CustomControl)).DefaultValue);
		Assert.IsFalse((bool)Control.IsTabStopProperty.GetMetadata(typeof(UserControl)).DefaultValue);
		Assert.IsFalse((bool)Control.IsTabStopProperty.GetMetadata(typeof(CustomUserControl)).DefaultValue);
	}
}
