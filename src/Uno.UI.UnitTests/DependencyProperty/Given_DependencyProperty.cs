using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions.Execution;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.DataBinding;
using Uno.UI.Dispatching;
using Uno.UI.Xaml;
using Microsoft.UI;
using Windows.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Uno.UI.Tests.BinderTests
{
	[UITestClass]
	public partial class Given_DependencyProperty
	{
		[ClassInitialize]
		public static void Init(TestContext ctx)
		{
		}

		[TestMethod]
		public void When_SetValue_and_NoMetadata()
		{
			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_SetValue_and_NoMetadata), typeof(string), typeof(MockDependencyObject), null);

			SUT.SetValue(testProperty, "test");

			Assert.AreEqual("test", SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_GetDefaultValue()
		{
			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_GetDefaultValue), typeof(string), typeof(MockDependencyObject), new PropertyMetadata("42"));

			Assert.AreEqual("42", SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_GetDefaultValue_And_PropertyType_Is_ValueType_And_No_DefaultValue()
		{
			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_GetDefaultValue_And_PropertyType_Is_ValueType_And_No_DefaultValue), typeof(int), typeof(MockDependencyObject), null);

			Assert.AreEqual(default(int), SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_GetDefaultValue_And_PropertyType_Is_ValueType_And_DefaultValue_Is_Null()
		{
			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_GetDefaultValue_And_PropertyType_Is_ValueType_And_DefaultValue_Is_Null), typeof(int), typeof(MockDependencyObject), new PropertyMetadata(null));

			Assert.AreEqual(default(int), SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_GetDefaultValue_And_PropertyType_Is_ValueType_And_DefaultValue_Is_Different_Type()
		{
			var defaultValue = "test";

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_GetDefaultValue_And_PropertyType_Is_ValueType_And_DefaultValue_Is_Different_Type), typeof(int), typeof(MockDependencyObject), new PropertyMetadata(defaultValue));

			Assert.AreEqual(defaultValue, SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_SetValue_Registration_NotRaised()
		{
			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_SetValue_Registration_NotRaised), typeof(string), typeof(MockDependencyObject), new PropertyMetadata("42"));

			SUT.RegisterDisposablePropertyChangedCallback(testProperty, (s, e) =>
			{
				Assert.Fail();
			});

			Assert.AreEqual("42", SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_SetValue_and_NoDefaultValue_Registration_Raised()
		{
			bool raised = false;

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_SetValue_and_NoDefaultValue_Registration_Raised), typeof(string), typeof(MockDependencyObject), null);

			SUT.RegisterDisposablePropertyChangedCallback(testProperty, (s, e) =>
			{
				Assert.AreEqual("test", e.NewValue);
				Assert.IsNull(e.OldValue);
				raised = true;
			});

			Assert.IsNull(SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, "test");

			Assert.AreEqual("test", SUT.GetValue(testProperty));
			Assert.IsTrue(raised);
		}

		[TestMethod]
		public void When_SetValue_and_DefaultValue_Registration_Raised()
		{
			bool raised = false;

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_SetValue_and_DefaultValue_Registration_Raised), typeof(string), typeof(MockDependencyObject), new PropertyMetadata("42"));

			SUT.RegisterDisposablePropertyChangedCallback(testProperty, (s, e) =>
			{
				Assert.AreEqual("test", e.NewValue);
				Assert.AreEqual("42", e.OldValue);
				raised = true;
			});

			Assert.AreEqual("42", SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, "test");

			Assert.AreEqual("test", SUT.GetValue(testProperty));
			Assert.IsTrue(raised);
		}

		[TestMethod]
		public void When_SetValue_and_DefaultValue_Registration_RaisedTwice()
		{
			int raisedCount = 0;

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_SetValue_and_DefaultValue_Registration_RaisedTwice), typeof(string), typeof(MockDependencyObject), new PropertyMetadata("42"));

			SUT.RegisterDisposablePropertyChangedCallback(testProperty, (s, e) =>
			{

				if (raisedCount == 0)
				{
					Assert.AreEqual("test", e.NewValue);
					Assert.AreEqual("42", e.OldValue);
				}
				else if (raisedCount == 1)
				{
					Assert.AreEqual("test2", e.NewValue);
					Assert.AreEqual("test", e.OldValue);
				}

				raisedCount++;
			});

			Assert.AreEqual("42", SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, "test");
			Assert.AreEqual("test", SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, "test2");
			Assert.AreEqual("test2", SUT.GetValue(testProperty));

			Assert.AreEqual(2, raisedCount);
		}

		[TestMethod]
		public void When_SetValue_And_DefaultValue_Then_StaticRegistration_NotRaised()
		{
			PropertyChangedCallback cb = (s, e) =>
			{
				Assert.Fail();
			};

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_SetValue_And_DefaultValue_Then_StaticRegistration_NotRaised), typeof(string), typeof(MockDependencyObject), new PropertyMetadata("42", cb));

			Assert.AreEqual("42", SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_SetValue_And_NoDefaultValue_Then_StaticRegistration_NotRaised()
		{
			PropertyChangedCallback cb = (s, e) =>
			{
				Assert.Fail();
			};

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_SetValue_And_NoDefaultValue_Then_StaticRegistration_NotRaised), typeof(string), typeof(MockDependencyObject), new PropertyMetadata(null, cb));

			Assert.IsNull(SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_SetValue_And_DefaultValue_Then_StaticRegistration_Raised()
		{
			bool raised = false;

			PropertyChangedCallback cb = (s, e) =>
			{
				Assert.AreEqual("test", e.NewValue);
				Assert.AreEqual("42", e.OldValue);
				raised = true;
			};

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_SetValue_And_DefaultValue_Then_StaticRegistration_Raised), typeof(string), typeof(MockDependencyObject), new PropertyMetadata("42", cb));

			SUT.SetValue(testProperty, "test");

			Assert.AreEqual("test", SUT.GetValue(testProperty));
			Assert.IsTrue(raised);
		}

		[TestMethod]
		public void When_SetValue_And_DefaultValue_Then_StaticRegistration_RaisedMultiple()
		{
			var raisedCount = 0;

			var SUT = new MockDependencyObject();

			PropertyChangedCallback cb = (s, e) =>
			{

				Assert.AreEqual(s, SUT);

				switch (raisedCount++)
				{
					case 0:
						Assert.AreEqual("42", e.OldValue);
						Assert.AreEqual("test", e.NewValue);
						break;
					case 1:
						Assert.AreEqual("test", e.OldValue);
						Assert.AreEqual("test2", e.NewValue);
						break;
					case 2:
						Assert.AreEqual("test2", e.OldValue);
						Assert.IsNull(e.NewValue);
						break;
				}
			};

			var testProperty = DependencyProperty.Register(nameof(When_SetValue_And_DefaultValue_Then_StaticRegistration_RaisedMultiple), typeof(string), typeof(MockDependencyObject), new PropertyMetadata("42", cb));

			SUT.SetValue(testProperty, "test");
			Assert.AreEqual("test", SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, "test2");
			Assert.AreEqual("test2", SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, null);
			Assert.IsNull(SUT.GetValue(testProperty));

			Assert.AreEqual(3, raisedCount);
		}

		[TestMethod]
		public void When_SetValue_Integer_And_SameValue_Then_RaisedOnce()
		{
			var raisedCount = 0;

			var SUT = new MockDependencyObject();

			PropertyChangedCallback cb = (s, e) =>
			{

				Assert.AreEqual(s, SUT);

				switch (raisedCount++)
				{
					case 0:
						Assert.AreEqual(0, e.OldValue);
						Assert.AreEqual(42, e.NewValue);
						break;

					case 1:
						Assert.AreEqual(42, e.OldValue);
						Assert.AreEqual(43, e.NewValue);
						break;

					default:
						Assert.Fail("Should be called only three times");
						break;
				}
			};

			var testProperty = DependencyProperty.Register(nameof(When_SetValue_Integer_And_SameValue_Then_RaisedOnce), typeof(int), typeof(MockDependencyObject), new PropertyMetadata(0, cb));

			SUT.SetValue(testProperty, 42);
			Assert.AreEqual(42, SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, 42);
			Assert.AreEqual(42, SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, 43);
			Assert.AreEqual(43, SUT.GetValue(testProperty));

			Assert.AreEqual(2, raisedCount);
		}

		[TestMethod]
		public void When_SetValue_Thickness_And_SameValue_Then_RaisedOnce()
		{
			var raisedCount = 0;

			var SUT = new MockDependencyObject();

			PropertyChangedCallback cb = (s, e) =>
			{

				Assert.AreEqual(s, SUT);

				switch (raisedCount++)
				{
					case 0:
						Assert.AreEqual(default(Thickness), e.OldValue);
						Assert.AreEqual(new Thickness(2), e.NewValue);
						break;

					case 1:
						Assert.AreEqual(new Thickness(2), e.OldValue);
						Assert.AreEqual(new Thickness(1), e.NewValue);
						break;

					default:
						Assert.Fail("Should be called only three times");
						break;
				}
			};

			var testProperty = DependencyProperty.Register(nameof(When_SetValue_Thickness_And_SameValue_Then_RaisedOnce), typeof(Thickness), typeof(MockDependencyObject), new PropertyMetadata(default(Thickness), cb));

			SUT.SetValue(testProperty, new Thickness(2));
			Assert.AreEqual(new Thickness(2), SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, new Thickness(2));
			Assert.AreEqual(new Thickness(2), SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, new Thickness(1));
			Assert.AreEqual(new Thickness(1), SUT.GetValue(testProperty));

			Assert.AreEqual(2, raisedCount);
		}

		[TestMethod]
		public void When_SetValue_Reference_And_SameValue_Then_RaisedOnce()
		{
			var raisedCount = 0;

			var SUT = new MockDependencyObject();

			var o1 = new object();
			var o2 = new object();

			PropertyChangedCallback cb = (s, e) =>
			{

				Assert.AreEqual(s, SUT);

				switch (raisedCount++)
				{
					case 0:
						Assert.IsNull(e.OldValue);
						Assert.AreEqual(o1, e.NewValue);
						break;

					case 1:
						Assert.AreEqual(o1, e.OldValue);
						Assert.AreEqual(o2, e.NewValue);
						break;

					default:
						Assert.Fail("Should be called only three times");
						break;
				}
			};

			var testProperty = DependencyProperty.Register(nameof(When_SetValue_Reference_And_SameValue_Then_RaisedOnce), typeof(object), typeof(MockDependencyObject), new PropertyMetadata(null, cb));

			SUT.SetValue(testProperty, o1);
			Assert.AreEqual(o1, SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, o1);
			Assert.AreEqual(o1, SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, o2);
			Assert.AreEqual(o2, SUT.GetValue(testProperty));

			Assert.AreEqual(2, raisedCount);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23554")]
		[DataRow(false, false)]
		[DataRow(true, true)]
		[DataRow(false, true)]
		[DataRow(true, false)]
		public void When_Property_RegisterTwice_Then_Properties_Are_Independent(bool firstAttached, bool secondAttached)
		{
			// WinUI allocates a new property per registration (MetadataAPI::RegisterDependencyProperty).
			var name = $"{nameof(When_Property_RegisterTwice_Then_Properties_Are_Independent)}_{firstAttached}_{secondAttached}";
			var secondCallbackCount = 0;

			var first = RegisterProperty(name, typeof(string), typeof(MockDependencyObject), new PropertyMetadata("first"), firstAttached);
			var second = RegisterProperty(name, typeof(string), typeof(MockDependencyObject), new PropertyMetadata("second", new PropertyChangedCallback((_, _) => secondCallbackCount++)), secondAttached);

			Assert.AreNotSame(first, second);
			Assert.AreEqual(firstAttached, first.IsAttached);
			Assert.AreEqual(secondAttached, second.IsAttached);

			var SUT = new MockDependencyObject();
			Assert.AreEqual("first", SUT.GetValue(first));
			Assert.AreEqual("second", SUT.GetValue(second));

			SUT.SetValue(first, "changed");
			Assert.AreEqual("changed", SUT.GetValue(first));
			Assert.AreEqual("second", SUT.GetValue(second));
			Assert.AreEqual(0, secondCallbackCount);

			SUT.SetValue(second, "changed too");
			Assert.AreEqual("changed", SUT.GetValue(first));
			Assert.AreEqual(1, secondCallbackCount);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23554")]
		public void When_Property_RegisterTwice_With_Different_Type_Then_Properties_Are_Independent()
		{
			var name = nameof(When_Property_RegisterTwice_With_Different_Type_Then_Properties_Are_Independent);
			var first = DependencyProperty.Register(name, typeof(string), typeof(MockDependencyObject), new PropertyMetadata("first"));
			var second = DependencyProperty.Register(name, typeof(int), typeof(MockDependencyObject), new PropertyMetadata(42));

			var SUT = new MockDependencyObject();
			Assert.AreEqual("first", SUT.GetValue(first));
			Assert.AreEqual(42, SUT.GetValue(second));
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23554")]
		public void When_Property_RegisterTwice_Then_Name_Resolves_To_Last()
		{
			var name = nameof(When_Property_RegisterTwice_Then_Name_Resolves_To_Last);
			var first = DependencyProperty.Register(name, typeof(string), typeof(MockDependencyObject), new PropertyMetadata("first"));

			// Fills the lookup caches with the first property.
			Assert.AreSame(first, DependencyProperty.GetProperty(typeof(MockDependencyObject), name));
			Assert.AreSame(first, DependencyProperty.GetProperty(typeof(MockDependencyObject2), name));
			Assert.AreEqual("first", GetBoundValue());

			var second = DependencyProperty.Register(name, typeof(string), typeof(MockDependencyObject), new PropertyMetadata("second"));

			Assert.AreSame(second, DependencyProperty.GetProperty(typeof(MockDependencyObject), name));
			Assert.AreSame(second, DependencyProperty.GetProperty(typeof(MockDependencyObject2), name));
			Assert.AreEqual("second", GetBoundValue());

			object GetBoundValue()
			{
				var target = new MockDependencyObject();
				target.SetBinding(FrameworkElement.TagProperty, new Binding { Path = new PropertyPath(name), Source = new MockDependencyObject() });
				return target.Tag;
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23554")]
		public void When_BuiltIn_Property_Registered_Again_Then_Name_Resolves_To_BuiltIn()
		{
			// WinUI looks up the built-in properties before the custom ones (MetadataAPI::TryGetDependencyPropertyByName).
			var name = nameof(When_BuiltIn_Property_Registered_Again_Then_Name_Resolves_To_BuiltIn);
			var builtIn = DependencyProperty.Register(name, typeof(object), typeof(MockDependencyObject), new FrameworkPropertyMetadata("built-in"));
			var custom = DependencyProperty.Register(name, typeof(object), typeof(MockDependencyObject), new PropertyMetadata("custom"));

			Assert.AreNotSame(builtIn, custom);
			Assert.AreSame(builtIn, DependencyProperty.GetProperty(typeof(MockDependencyObject), name));
			Assert.AreEqual("custom", new MockDependencyObject().GetValue(custom));
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23554")]
		public void When_Same_Property_Registered_Concurrently()
		{
			const int threads = 8;
			const int properties = 200;

			var registered = new DependencyProperty[threads][];
			using var barrier = new Barrier(threads);

			var workers = Enumerable.Range(0, threads).Select(thread => Task.Factory.StartNew(() =>
			{
				registered[thread] = new DependencyProperty[properties];
				for (var i = 0; i < properties; i++)
				{
					Assert.IsTrue(barrier.SignalAndWait(TimeSpan.FromSeconds(10)), "Another thread failed to register.");
					registered[thread][i] = DependencyProperty.Register($"P{i}", typeof(string), typeof(ConcurrentRegistrationObject), new PropertyMetadata("42"));
				}
			}, TaskCreationOptions.LongRunning)).ToArray();

			Task.WaitAll(workers);

			Assert.AreEqual(threads * properties, registered.SelectMany(p => p).Distinct().Count());
			for (var i = 0; i < properties; i++)
			{
				var byName = DependencyProperty.GetProperty(typeof(ConcurrentRegistrationObject), $"P{i}");
				Assert.IsTrue(registered.Any(p => p[i] == byName), $"P{i} doesn't resolve by name.");
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23554")]
		public void When_Name_Replaced_On_Another_Thread_Then_Binding_Uses_Last()
		{
			var name = nameof(When_Name_Replaced_On_Another_Thread_Then_Binding_Uses_Last);
			DependencyProperty.Register(name, typeof(string), typeof(MockDependencyObject), new PropertyMetadata("first"));
			Assert.AreEqual("first", GetBoundValue());

			RunOnThreadWithoutAccess(() => false, () =>
				DependencyProperty.Register(name, typeof(string), typeof(MockDependencyObject), new PropertyMetadata("second")));

			Assert.AreEqual("second", GetBoundValue());

			object GetBoundValue()
			{
				var target = new MockDependencyObject();
				target.SetBinding(FrameworkElement.TagProperty, new Binding { Path = new PropertyPath(name), Source = new MockDependencyObject() });
				return target.Tag;
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23554")]
		public void When_Name_Replaced_Before_Host_Started()
		{
			var name = nameof(When_Name_Replaced_Before_Host_Started);
			DependencyProperty second = null;

			// A static constructor can run before the host has set up the dispatcher.
			RunOnThreadWithoutAccess(() => throw new InvalidOperationException("The dispatcher isn't ready yet."), () =>
			{
				DependencyProperty.Register(name, typeof(string), typeof(MockDependencyObject), new PropertyMetadata("first"));
				second = DependencyProperty.Register(name, typeof(string), typeof(MockDependencyObject), new PropertyMetadata("second"));
			});

			Assert.AreSame(second, DependencyProperty.GetProperty(typeof(MockDependencyObject), name));
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23554")]
		public void When_Name_Replaced_During_Lookups_Then_Resolves_To_Last()
		{
			const int properties = 50;
			const int replacements = 200;

			var names = Enumerable.Range(0, properties).Select(i => $"{nameof(When_Name_Replaced_During_Lookups_Then_Resolves_To_Last)}{i}").ToArray();
			var last = names.Select(Register).ToArray();

			for (var round = 0; round < replacements; round++)
			{
				using var start = new Barrier(2);
				var registration = Task.Factory.StartNew(() =>
				{
					Assert.IsTrue(start.SignalAndWait(TimeSpan.FromSeconds(10)));
					for (var i = 0; i < properties; i++)
					{
						last[i] = Register(names[i]);
					}
				}, TaskCreationOptions.LongRunning);

				Assert.IsTrue(start.SignalAndWait(TimeSpan.FromSeconds(10)));
				while (!registration.IsCompleted)
				{
					foreach (var name in names)
					{
						Assert.IsNotNull(DependencyProperty.GetProperty(typeof(MockDependencyObject2), name));
					}
				}

				registration.GetAwaiter().GetResult();
				for (var i = 0; i < properties; i++)
				{
					Assert.AreSame(last[i], DependencyProperty.GetProperty(typeof(MockDependencyObject2), names[i]), $"{names[i]} is stale in round {round}.");
				}
			}

			static DependencyProperty Register(string name)
				=> DependencyProperty.Register(name, typeof(string), typeof(MockDependencyObject), new PropertyMetadata("42"));
		}

		private static void RunOnThreadWithoutAccess(Func<bool> hasThreadAccess, Action action)
		{
			var previous = NativeDispatcher.HasThreadAccessOverride;
			NativeDispatcher.HasThreadAccessOverride = hasThreadAccess;
			try
			{
				// A new thread, because HasThreadAccess is cached per thread.
				Task.Factory.StartNew(action, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).GetAwaiter().GetResult();
			}
			finally
			{
				NativeDispatcher.HasThreadAccessOverride = previous;
			}
		}

		private static DependencyProperty RegisterProperty(string name, Type propertyType, Type ownerType, PropertyMetadata metadata, bool attached)
			=> attached
				? DependencyProperty.RegisterAttached(name, propertyType, ownerType, metadata)
				: DependencyProperty.Register(name, propertyType, ownerType, metadata);

		[TestMethod]
		public void When_Local_Value_Cleared_Then_Default_Returned()
		{
			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_Local_Value_Cleared_Then_Default_Returned), typeof(string), typeof(MockDependencyObject), new PropertyMetadata("42"));

			SUT.SetValue(testProperty, "Not42");

			Assert.AreEqual("Not42", SUT.GetValue(testProperty));

			SUT.ClearValue(testProperty);

			Assert.AreEqual("42", SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_Two_Precedences_Set_Then_Only_Highest_Returned()
		{
			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_Two_Precedences_Set_Then_Only_Highest_Returned), typeof(string), typeof(MockDependencyObject), new PropertyMetadata("42"));

			SUT.SetValue(testProperty, "Not42");
			SUT.SetValue(testProperty, "ALowPriorityValue", DependencyPropertyValuePrecedences.BuiltInStyle);

			Assert.AreEqual("Not42", SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_Each_Precedence_Set_Then_Highest_Wins()
		{
			var testProperty = DependencyProperty.Register(nameof(When_Each_Precedence_Set_Then_Highest_Wins), typeof(string), typeof(MockDependencyObject), new PropertyMetadata("default"));
			var SUT = new MockDependencyObject();

			// No value set: the metadata default value is used.
			Assert.AreEqual(DependencyPropertyValuePrecedences.DefaultValue, SUT.GetCurrentHighestValuePrecedence(testProperty));
			Assert.AreEqual("default", SUT.GetValue(testProperty));

			// Set each precedence from weakest to strongest; each one must win over the previous,
			// validating the ordinal ordering of the surviving precedences.
			SUT.SetValue(testProperty, "builtInStyle", DependencyPropertyValuePrecedences.BuiltInStyle);
			Assert.AreEqual(DependencyPropertyValuePrecedences.BuiltInStyle, SUT.GetCurrentHighestValuePrecedence(testProperty));
			Assert.AreEqual("builtInStyle", SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, "style", DependencyPropertyValuePrecedences.Style);
			Assert.AreEqual(DependencyPropertyValuePrecedences.Style, SUT.GetCurrentHighestValuePrecedence(testProperty));
			Assert.AreEqual("style", SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, "local", DependencyPropertyValuePrecedences.Local);
			Assert.AreEqual(DependencyPropertyValuePrecedences.Local, SUT.GetCurrentHighestValuePrecedence(testProperty));
			Assert.AreEqual("local", SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, "animation", DependencyPropertyValuePrecedences.Animations);
			Assert.AreEqual(DependencyPropertyValuePrecedences.Animations, SUT.GetCurrentHighestValuePrecedence(testProperty));
			Assert.AreEqual("animation", SUT.GetValue(testProperty));

			// Clearing the animation modifier falls back to the local value.
			SUT.ClearValue(testProperty, DependencyPropertyValuePrecedences.Animations);
			Assert.AreEqual(DependencyPropertyValuePrecedences.Local, SUT.GetCurrentHighestValuePrecedence(testProperty));
			Assert.AreEqual("local", SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_BuiltInStyle_Set_Then_Takes_Precedence_Over_Inherited_Value()
		{
			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_BuiltInStyle_Set_Then_Takes_Precedence_Over_Inherited_Value),
				typeof(string),
				typeof(MockDependencyObject),
				new PropertyMetadata("default"));

			SUT.SetValue(testProperty, "inherited", DependencyPropertyValuePrecedences.Inheritance);
			Assert.AreEqual(DependencyPropertyValuePrecedences.Inheritance, SUT.GetCurrentHighestValuePrecedence(testProperty));

			// BuiltInStyle (default style from Generic.xaml) must win over an inherited value, matching WinUI.
			SUT.SetValue(testProperty, "builtInStyle", DependencyPropertyValuePrecedences.BuiltInStyle);
			Assert.AreEqual(DependencyPropertyValuePrecedences.BuiltInStyle, SUT.GetCurrentHighestValuePrecedence(testProperty));
			Assert.AreEqual("builtInStyle", SUT.GetValue(testProperty));

			// Clearing the built-in style falls back to the inherited value.
			SUT.ClearValue(testProperty, DependencyPropertyValuePrecedences.BuiltInStyle);
			Assert.AreEqual(DependencyPropertyValuePrecedences.Inheritance, SUT.GetCurrentHighestValuePrecedence(testProperty));
			Assert.AreEqual("inherited", SUT.GetValue(testProperty));
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26613")]
		public void When_Panel_Forwarding_Inherited_Value_Is_Moved_Then_Descendants_Follow_New_Host()
		{
			var disabledHost = new UserControl { IsEnabled = false };
			var panel = new Grid();
			var button = new Button();
			panel.Children.Add(button);

			disabledHost.Content = panel;
			Assert.IsFalse(button.IsEnabled, "Button under a disabled host");

			disabledHost.Content = null;
			var enabledHost = new UserControl { Content = panel };
			Assert.IsTrue(button.IsEnabled, "Button moved to an enabled host");

			enabledHost.Content = null;
			var otherDisabledHost = new UserControl { IsEnabled = false, Content = panel };
			Assert.IsFalse(button.IsEnabled, "Button moved back to a disabled host");
			GC.KeepAlive(otherDisabledHost);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26613")]
		public void When_Nested_Panels_Forwarding_Inherited_Value_Are_Moved_Then_Descendants_Follow_New_Host()
		{
			var disabledHost = new UserControl { IsEnabled = false };
			var outerPanel = new Grid();
			var innerBorder = new Border();
			var button = new Button();
			innerBorder.Child = button;
			outerPanel.Children.Add(innerBorder);

			disabledHost.Content = outerPanel;
			Assert.IsFalse(button.IsEnabled, "Button under a disabled host");

			disabledHost.Content = null;
			var enabledHost = new UserControl { Content = outerPanel };
			Assert.IsTrue(button.IsEnabled, "Outer panel moved to an enabled host");

			enabledHost.Content = null;
			disabledHost.Content = outerPanel;
			outerPanel.Children.Remove(innerBorder);
			var otherEnabledHost = new UserControl { Content = innerBorder };
			Assert.IsTrue(button.IsEnabled, "Inner border moved out of the disabled subtree");
			GC.KeepAlive(otherEnabledHost);
		}

		[TestMethod]
		public void When_Panel_With_Own_Inherited_Attached_Value_Is_Detached_Then_Descendants_Keep_It()
		{
			var property = DependencyProperty.RegisterAttached(
				nameof(When_Panel_With_Own_Inherited_Attached_Value_Is_Detached_Then_Descendants_Keep_It),
				typeof(string),
				typeof(Given_DependencyProperty),
				new FrameworkPropertyMetadata("default", FrameworkPropertyMetadataOptions.Inherits));

			var host = new UserControl();
			var panel = new Grid();
			var child = new Border();
			panel.Children.Add(child);
			panel.SetValue(property, "panel");
			host.Content = panel;
			Assert.AreEqual("panel", child.GetValue(property), "Child of the panel setting the value");

			host.Content = null;
			Assert.AreEqual("panel", child.GetValue(property), "Value set on the detached panel itself is not stale");
		}

		[TestMethod]
		public void When_Panel_Forwarding_Foreground_Is_Moved_Then_Descendants_Follow_New_Host()
		{
			var hostBrush = new SolidColorBrush(Colors.Red);
			var styledHost = new UserControl { Foreground = hostBrush };
			var panel = new Grid();
			var textBlock = new TextBlock();
			panel.Children.Add(textBlock);

			styledHost.Content = panel;
			Assert.AreSame(hostBrush, textBlock.Foreground, "TextBlock under the styled host");

			styledHost.Content = null;
			var plainHost = new UserControl { Content = panel };
			Assert.AreNotSame(hostBrush, textBlock.Foreground, "TextBlock moved to a host without Foreground");
			GC.KeepAlive(plainHost);
		}

		[TestMethod]
		[DataRow(true)]
		[DataRow(false)]
		public void When_Moved_Then_CanExecute_False_Button_Stays_Disabled(bool moveParentPanel)
		{
			var hostA = new UserControl { IsEnabled = true };
			var button = new Button { Command = new NeverExecutableCommand() };
			var panel = new Grid();
			FrameworkElement moved = moveParentPanel ? panel : button;
			if (moveParentPanel)
			{
				panel.Children.Add(button);
			}

			hostA.Content = moved;
			Assert.IsFalse(button.IsEnabled, "Button whose command can't execute, before the move");

			hostA.Content = null;
			var hostB = new UserControl { Content = moved };
			Assert.IsFalse(button.IsEnabled, "Button whose command can't execute, after the move");
			GC.KeepAlive(hostB);
		}

		[TestMethod]
		public void When_Local_IsEnabled_Cleared_Then_CanExecute_False_Button_Stays_Disabled()
		{
			var button = new Button { Command = new NeverExecutableCommand(), IsEnabled = true };
			Assert.IsFalse(button.IsEnabled, "Button whose command can't execute, with a local IsEnabled");

			button.ClearValue(Control.IsEnabledProperty);
			Assert.IsFalse(button.IsEnabled, "Button whose command can't execute, after clearing IsEnabled");
		}

		private sealed class NeverExecutableCommand : System.Windows.Input.ICommand
		{
			public event EventHandler CanExecuteChanged { add { } remove { } }

			public bool CanExecute(object parameter) => false;

			public void Execute(object parameter) { }
		}

		[TestMethod]
		public void When_Animating_And_Animation_Is_Done_Then_Returns_Local()
		{
			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_Animating_And_Animation_Is_Done_Then_Returns_Local), typeof(string), typeof(MockDependencyObject), new PropertyMetadata("42"));

			SUT.SetValue(testProperty, "Not42");

			Assert.AreEqual("Not42", SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, "TheAnimatedValue", DependencyPropertyValuePrecedences.Animations);

			Assert.AreEqual("TheAnimatedValue", SUT.GetValue(testProperty));

			SUT.ClearValue(testProperty, DependencyPropertyValuePrecedences.Animations);

			Assert.AreEqual("Not42", SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_Setting_UnsetValue_Then_Property_Reverts_To_Default()
		{
			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_Setting_UnsetValue_Then_Property_Reverts_To_Default), typeof(string), typeof(MockDependencyObject), new PropertyMetadata("42"));

			SUT.SetValue(testProperty, "Not42");

			Assert.AreEqual("Not42", SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, DependencyProperty.UnsetValue);

			Assert.AreEqual("42", SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_Setting_UnsetValue_On_DefaultValue_Then_Fails()
		{
			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_Setting_UnsetValue_On_DefaultValue_Then_Fails), typeof(string), typeof(MockDependencyObject), new PropertyMetadata("42"));
			Assert.ThrowsExactly<InvalidOperationException>(() => SUT.SetValue(testProperty, DependencyProperty.UnsetValue, DependencyPropertyValuePrecedences.DefaultValue));
		}

		[TestMethod]
		public void When_Setting_Value_Then_Current_Highest_Is_Local()
		{
			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_Setting_Value_Then_Current_Highest_Is_Local), typeof(string), typeof(MockDependencyObject), new PropertyMetadata("42"));

			SUT.SetValue(testProperty, "Not42");

			Assert.AreEqual("Not42", SUT.GetValue(testProperty));

			Assert.AreEqual(DependencyPropertyValuePrecedences.Local, SUT.GetCurrentHighestValuePrecedence(testProperty));
		}

		[TestMethod]
		public void When_ClearValue_and_Value_Was_Set_Then_Callback_Raised()
		{
			bool raised = false;

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_ClearValue_and_Value_Was_Set_Then_Callback_Raised), typeof(string), typeof(MockDependencyObject), null);

			SUT.SetValue(testProperty, "test");

			SUT.RegisterDisposablePropertyChangedCallback(testProperty, (s, e) =>
			{
				Assert.IsNull(e.NewValue);
				Assert.AreEqual("test", e.OldValue);
				raised = true;
			});

			Assert.AreEqual("test", SUT.GetValue(testProperty));

			SUT.ClearValue(testProperty);

			Assert.IsNull(SUT.GetValue(testProperty));
			Assert.IsTrue(raised);
		}

		[TestMethod]
		public void When_SetValue_Null_And_PropertyType_Is_ValueType_Then_GetValue_Explicit_DefaultValue()
		{
			var defaultValue = 42;

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_SetValue_Null_And_PropertyType_Is_ValueType_Then_GetValue_Explicit_DefaultValue),
				typeof(int),
				typeof(MockDependencyObject),
				new PropertyMetadata(defaultValue)
			);

			SUT.SetValue(testProperty, null);

			Assert.AreEqual(defaultValue, SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_SetValue_Null_And_PropertyType_Is_ValueType_Then_GetValue_Implicit_DefaultValue()
		{
			var defaultValue = default(int);

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_SetValue_Null_And_PropertyType_Is_ValueType_Then_GetValue_Implicit_DefaultValue),
				typeof(int),
				typeof(MockDependencyObject),
				null
			);

			SUT.SetValue(testProperty, null);

			Assert.AreEqual(defaultValue, SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_CoerceValueCallback_Now_And_CoerceValue()
		{
			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_CoerceValueCallback_Now_And_CoerceValue),
				typeof(DateTime),
				typeof(MockDependencyObject),
				new PropertyMetadata(
					default(DateTime),
					null,
					Now
				)
			);

			Assert.AreEqual(default(DateTime), SUT.GetValue(testProperty));
			Assert.AreEqual(default(DateTime), SUT.GetValue(testProperty));

			var yesterday = DateTime.Now.AddDays(-1);
			SUT.SetValue(testProperty, yesterday);
			var now = SUT.GetValue(testProperty);
			Assert.AreNotEqual(yesterday, now);

			Assert.AreEqual(SUT.GetValue(testProperty), SUT.GetValue(testProperty));

			var time1 = SUT.GetValue(testProperty);
			var time2 = SUT.GetValue(testProperty);
			Assert.AreEqual(time1, time2);

			time1 = SUT.GetValue(testProperty);
			Thread.Sleep(1);
			SUT.SetValue(testProperty, null); // force coercion
			time2 = SUT.GetValue(testProperty);
			Assert.AreNotEqual(time1, time2);

			time1 = SUT.GetValue(testProperty);
			Thread.Sleep(1);
			SUT.CoerceValue(testProperty); // force coercion
			time2 = SUT.GetValue(testProperty);
			var a = time1 == time2;
			var b = time1.Equals(time2);
			var c = (DateTime)time2 > (DateTime)time1;
			Assert.AreNotEqual(time1, time2);
		}

		[TestMethod]
		public void When_CoerceValueCallback_Custom_And_CoerceValue()
		{
			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_CoerceValueCallback_Custom_And_CoerceValue),
				typeof(string),
				typeof(MockDependencyObject),
				new PropertyMetadata(
					null,
					null,
					Custom
				)
			);

			_customCoercion = "customValue";
			SUT.CoerceValue(testProperty);
			var coercedValue = SUT.GetValue(testProperty);

			Assert.AreEqual("customValue", coercedValue);
		}

		[TestMethod]
		public void When_CoerceValue_Reads_Property_Value()
		{
			var SUT = new MockDependencyObject();

			var previousValue = "Previous";
			var newValue = "New";

			Action callback = null;

			object Coerce(object dependencyObject, object baseValue, DependencyPropertyValuePrecedences _)
			{
				callback?.Invoke();

				return baseValue;
			}

			var property = DependencyProperty.Register(
				nameof(When_CoerceValue_Reads_Property_Value),
				typeof(string),
				typeof(MockDependencyObject),
				new PropertyMetadata(
					"",
					null,
					Coerce
				)
			);

			callback = () =>
			{
				var currentValue = SUT.GetValue(property);
				Assert.AreEqual("", currentValue);
			};

			SUT.SetValue(property, previousValue);

			callback = () =>
			{
				var currentValue = SUT.GetValue(property);
				Assert.AreEqual(previousValue, currentValue);
			};

			SUT.SetValue(property, newValue);
		}

		[TestMethod]
		public void When_CoerceValueCallback_ReturnNull_DefaultValue_Not_Coerced()
		{
			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_CoerceValueCallback_ReturnNull_DefaultValue_Not_Coerced),
				typeof(string),
				typeof(MockDependencyObject),
				new PropertyMetadata(
					"default",
					null,
					ReturnNull
				)
			);

			Assert.AreEqual("default", SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, "test");

			Assert.IsNull(SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, DependencyProperty.UnsetValue);

			Assert.AreEqual("default", SUT.GetValue(testProperty));

			SUT.SetValue(testProperty, "test");

			Assert.IsNull(SUT.GetValue(testProperty));

			SUT.ClearValue(testProperty);

			Assert.AreEqual("default", SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_CoerceValueCallback_PreventSet()
		{
			var defaultValue = 5;
			var baseValue = -10;

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_CoerceValueCallback_PreventSet),
				typeof(int),
				typeof(MockDependencyObject),
				new PropertyMetadata(
					defaultValue,
					null,
					PreventSet
				)
			);

			SUT.SetValue(testProperty, baseValue);

			var actualValue = SUT.GetValue(testProperty);

			Assert.AreEqual(defaultValue, actualValue);
		}

		[TestMethod]
		public void When_CoerceValueCallback_DoNothing()
		{
			var defaultValue = 5;
			var baseValue = -10;

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_CoerceValueCallback_DoNothing),
				typeof(int),
				typeof(MockDependencyObject),
				new PropertyMetadata(
					defaultValue,
					null,
					DoNothing
				)
			);

			SUT.SetValue(testProperty, baseValue);

			var actualValue = SUT.GetValue(testProperty);

			Assert.AreEqual(baseValue, actualValue);
		}

		[TestMethod]
		public void When_CoerceValueCallback_ReturnNull()
		{
			var defaultValue = "A";
			var baseValue = "B";

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_CoerceValueCallback_ReturnNull),
				typeof(string),
				typeof(MockDependencyObject),
				new PropertyMetadata(
					defaultValue,
					null,
					ReturnNull
				)
			);

			SUT.SetValue(testProperty, baseValue);

			var actualValue = SUT.GetValue(testProperty);

			Assert.IsNull(actualValue);
		}

		[TestMethod]
		public void When_CoerceValueCallback_ReadLocalValue()
		{
			var defaultValue = "A";
			var baseValue = "B";

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_CoerceValueCallback_ReadLocalValue),
				typeof(string),
				typeof(MockDependencyObject),
				new PropertyMetadata(
					defaultValue,
					null,
					ReturnNull
				)
			);

			SUT.SetValue(testProperty, baseValue);

			var actualValue = SUT.GetValue(testProperty);
			var localValue = SUT.ReadLocalValue(testProperty);

			Assert.IsNull(actualValue);
			Assert.AreEqual(baseValue, localValue);
		}

		[TestMethod]
		public void When_CoerceValueCallback_ReturnNull_Integer()
		{
			var defaultValue = 5;
			var baseValue = -10;

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_CoerceValueCallback_ReturnNull_Integer),
				typeof(int),
				typeof(MockDependencyObject),
				new PropertyMetadata(
					defaultValue,
					null,
					ReturnNull
				)
			);

			SUT.SetValue(testProperty, baseValue);

			var actualValue = SUT.GetValue(testProperty);

			Assert.AreEqual(defaultValue, actualValue);
		}

		[TestMethod]
		public void When_CoerceValueCallback_AbsoluteInteger()
		{
			var defaultValue = 5;
			var baseValue = -10;

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_CoerceValueCallback_AbsoluteInteger),
				typeof(int),
				typeof(MockDependencyObject),
				new PropertyMetadata(
					defaultValue,
					null,
					AbsoluteInteger
				)
			);

			SUT.SetValue(testProperty, baseValue);

			var actualValue = SUT.GetValue(testProperty);

			Assert.AreEqual(Math.Abs(baseValue), actualValue);
		}

		[TestMethod]
		public void When_CoerceValueCallback_IgnoreNegative()
		{
			var defaultValue = 5;
			var baseValue = -10;

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_CoerceValueCallback_IgnoreNegative),
				typeof(int),
				typeof(MockDependencyObject),
				new PropertyMetadata(
					defaultValue,
					null,
					IgnoreNegative
				)
			);

			SUT.SetValue(testProperty, baseValue);

			var actualValue = SUT.GetValue(testProperty);

			Assert.AreEqual(defaultValue, actualValue);
		}

		[TestMethod]
		public void When_CoerceValueCallback_StringTake10()
		{
			var defaultValue = "";
			var baseValue = "ABCDEFGHIJKLMNOP";

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_CoerceValueCallback_StringTake10),
				typeof(int),
				typeof(MockDependencyObject),
				new PropertyMetadata(
					defaultValue,
					null,
					StringTake10
				)
			);

			SUT.SetValue(testProperty, baseValue);

			var actualValue = SUT.GetValue(testProperty);

			Assert.AreEqual("ABCDEFGHIJ", actualValue);
		}

		[TestMethod]
		public void When_CorceValueCallback_Now()
		{
			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_CorceValueCallback_Now),
				typeof(DateTime),
				typeof(MockDependencyObject),
				new PropertyMetadata(
					default(DateTime),
					null,
					Now
				)
			);

			var defaultValue = (DateTime)SUT.GetValue(testProperty);

			SUT.SetValue(testProperty, null);

			var actualValue = (DateTime)SUT.GetValue(testProperty);

			var later = DateTime.Now.AddMinutes(1);
			Assert.IsTrue(defaultValue < actualValue && actualValue < later);
		}

		#region CoerceValueCallbacks

		private object PreventSet(object dependencyObject, object baseValue, DependencyPropertyValuePrecedences _)
		{
			return DependencyProperty.UnsetValue;
		}

		private object DoNothing(object dependencyObject, object baseValue, DependencyPropertyValuePrecedences _)
		{
			return baseValue;
		}

		private object ReturnNull(object dependencyObject, object baseValue, DependencyPropertyValuePrecedences _)
		{
			return null;
		}

		private object AbsoluteInteger(object dependencyObject, object baseValue, DependencyPropertyValuePrecedences _)
		{
			return Math.Abs((int)baseValue);
		}

		private object IgnoreNegative(object dependencyObject, object baseValue, DependencyPropertyValuePrecedences _)
		{
			return (int)baseValue < 0
				? DependencyProperty.UnsetValue
				: baseValue;
		}

		private object StringTake10(object dependencyObject, object baseValue, DependencyPropertyValuePrecedences _)
		{
			return new string(((string)baseValue).Take(10).ToArray());
		}

		private object Now(object dependencyObject, object baseValue, DependencyPropertyValuePrecedences _)
		{
			return DateTime.Now;
		}

		private static object _customCoercion;
		private object Custom(object dependencyObject, object baseValue, DependencyPropertyValuePrecedences _)
		{
			if (_customCoercion != null)
			{
				var coercedValue = _customCoercion;
				_customCoercion = null;
				return coercedValue;
			}

			return baseValue;
		}

		#endregion

		[TestMethod]
		public void When_PropertyMetadata_Is_Null()
		{
			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_PropertyMetadata_Is_Null),
				typeof(string),
				typeof(MockDependencyObject),
				null
			);

			var metadata = testProperty.GetMetadata(typeof(MockDependencyObject));

			Assert.IsNotNull(metadata);
			Assert.IsNull(metadata.CoerceValueCallback);
			Assert.IsNull(metadata.PropertyChangedCallback);
			Assert.IsNull(metadata.DefaultValue);
		}

		[TestMethod]
		public void When_SetValue_With_Coercion_Precedence_Then_Fail()
		{
			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_SetValue_With_Coercion_Precedence_Then_Fail),
				typeof(string),
				typeof(MockDependencyObject),
				null
			);
			Assert.ThrowsExactly<ArgumentException>(() => SUT.SetValue(testProperty, "test", DependencyPropertyValuePrecedences.Coercion));
		}

		[TestMethod]
		public void When_SetValue_Inheritance_And_CoerceValue_Then_GetValue_Local_Is_UnsetValue()
		{
			var SUT = new MyDependencyObject1();

			SUT.SetValue(MyDependencyObject1.MyPropertyProperty, "value", DependencyPropertyValuePrecedences.Inheritance);
			SUT.CoerceValue(MyDependencyObject1.MyPropertyProperty);

			Assert.AreEqual(DependencyProperty.UnsetValue, SUT.ReadLocalValue(MyDependencyObject1.MyPropertyProperty));
		}

		[TestMethod]
		public void When_SetValue_TypeA_On_PropertyType_Of_TypeB_Then_GetValue_Of_TypeA()
		{
			var value = "test";

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(nameof(When_SetValue_TypeA_On_PropertyType_Of_TypeB_Then_GetValue_Of_TypeA), typeof(int), typeof(MockDependencyObject), null);

			SUT.SetValue(testProperty, value);

			Assert.AreEqual(value, SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_SetValue_Null_And_PropertyType_Is_ReferenceType_Then_GetValue_Null()
		{
			var defaultValue = "42";

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_SetValue_Null_And_PropertyType_Is_ReferenceType_Then_GetValue_Null),
				typeof(string),
				typeof(MockDependencyObject),
				new PropertyMetadata(defaultValue)
			);

			SUT.SetValue(testProperty, null);

			var value = SUT.GetValue(testProperty);

			Assert.IsNull(SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_SetValue_Null_And_PropertyType_Is_Nullable_ValueType_Then_GetValue_Null()
		{
			var defaultValue = 42;

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_SetValue_Null_And_PropertyType_Is_Nullable_ValueType_Then_GetValue_Null),
				typeof(int?),
				typeof(MockDependencyObject),
				new PropertyMetadata(defaultValue)
			);

			SUT.SetValue(testProperty, null);

			Assert.IsNull(SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_SetValue_Null_And_PropertyType_Is_ValueType_Then_GetValue_DefaultValue()
		{
			var defaultValue = 42;

			var SUT = new MockDependencyObject();
			var testProperty = DependencyProperty.Register(
				nameof(When_SetValue_Null_And_PropertyType_Is_ValueType_Then_GetValue_DefaultValue),
				typeof(int),
				typeof(MockDependencyObject),
				new PropertyMetadata(defaultValue)
			);

			SUT.SetValue(testProperty, null);

			var value = SUT.GetValue(testProperty);

			Assert.AreEqual(defaultValue, SUT.GetValue(testProperty));
		}

		[TestMethod]
		public void When_SetValue_And_RegisterPropertyChangedCallback()
		{
			var SUT = new SimpleDependencyObject1();

			int invocations = 0;

			var registration1 = SUT.RegisterPropertyChangedCallback(
				SimpleDependencyObject1.MyPropertyProperty,
				(s, e) =>
				{
					invocations++;
				}
			);

			SUT.SetValue(SimpleDependencyObject1.MyPropertyProperty, "42");

			var value = SUT.GetValue(SimpleDependencyObject1.MyPropertyProperty);

			Assert.AreEqual("42", value);
			Assert.AreEqual(1, invocations);
			Assert.AreEqual(1, SUT.ChangedCallbackCount);

			SUT.UnregisterPropertyChangedCallback(SimpleDependencyObject1.MyPropertyProperty, registration1);

			SUT.SetValue(SimpleDependencyObject1.MyPropertyProperty, "43");

			Assert.AreEqual(1, invocations);
			Assert.AreEqual(2, SUT.ChangedCallbackCount);
		}

		[TestMethod]
		public void When_SetValue_And_RegisterPropertyChangedCallback_Recurse()
		{
			var SUT = new SimpleDependencyObject1();

			int invocations = 0;
			int invocations2 = 0;
			long registration2 = 0;

			var registration1 = SUT.RegisterPropertyChangedCallback(
				SimpleDependencyObject1.MyPropertyProperty,
				(s, e) =>
				{
					invocations++;

					registration2 = SUT.RegisterPropertyChangedCallback(
						SimpleDependencyObject1.MyPropertyProperty,
						(s2, e2) =>
						{
							invocations2++;
						}
					);
				}
			);

			SUT.SetValue(SimpleDependencyObject1.MyPropertyProperty, "42");

			var value = SUT.GetValue(SimpleDependencyObject1.MyPropertyProperty);

			Assert.AreEqual("42", value);
			Assert.AreEqual(1, invocations);
			Assert.AreEqual(1, SUT.ChangedCallbackCount);
			Assert.AreEqual(0, invocations2);

			SUT.UnregisterPropertyChangedCallback(SimpleDependencyObject1.MyPropertyProperty, registration1);

			SUT.SetValue(SimpleDependencyObject1.MyPropertyProperty, "43");

			Assert.AreEqual(1, invocations);
			Assert.AreEqual(1, invocations2);
			Assert.AreEqual(2, SUT.ChangedCallbackCount);
		}

		[TestMethod]
		public void When_ManualRegister()
		{
			// Try reading the property before it gets registered to validate against caches cleanup
			Assert.IsNull(DependencyProperty.GetProperty(typeof(MockDependencyObject), "TestProperty"));

			var dp1 = DependencyProperty.Register("TestProperty", typeof(string), typeof(MockDependencyObject), new PropertyMetadata(null));

			var o = new MockDependencyObject();
			o.SetBinding(dp1, new Binding { Path = new PropertyPath("MyProperty") });

			o.DataContext = new { MyProperty = "42" };

			Assert.AreEqual("42", o.GetValue(dp1));

			var dp1p = DependencyProperty.GetProperty(typeof(MockDependencyObject), "TestProperty");

			Assert.IsNotNull(dp1p);
		}

		[TestMethod]
		public void When_SetValue_With_Nested_Callbacks()
		{
			var SUT = new MockDependencyObject();

			DependencyProperty property1 = null;
			DependencyProperty property2 = null;
			DependencyProperty property3 = null;

			PropertyChangedCallback OnProperty1Changed = (s, e) =>
			{
				SUT.SetValue(property3, 0); // we expect value 0 to be overwritten by property2's callback
				SUT.SetValue(property2, 2);
			};

			PropertyChangedCallback OnProperty2Changed = (s, e) =>
			{
				SUT.SetValue(property3, 3);
			};

			PropertyChangedCallback OnProperty3Changed = (s, e) =>
			{
			};

			property1 = DependencyProperty.Register("Property1", typeof(int), typeof(MockDependencyObject), new PropertyMetadata(0, OnProperty1Changed));
			property2 = DependencyProperty.Register("Property2", typeof(int), typeof(MockDependencyObject), new PropertyMetadata(0, OnProperty2Changed));
			property3 = DependencyProperty.Register("Property3", typeof(int), typeof(MockDependencyObject), new PropertyMetadata(0, OnProperty3Changed));

			SUT.SetValue(property1, 1);

			Assert.AreEqual(1, SUT.GetValue(property1));
			Assert.AreEqual(2, SUT.GetValue(property2));
			Assert.AreEqual(3, SUT.GetValue(property3));
		}

		[TestMethod]
		public void When_AddCallback_OnPropertyChanged()
		{
			var brush = new SolidColorBrush();
			IDisposable disposable = null;
			IDisposable disposable2 = null;
			disposable = brush.RegisterDisposablePropertyChangedCallback(OnBrushChanged);

			void OnBrushChanged(ManagedWeakReference instance, DependencyProperty property, DependencyPropertyChangedEventArgs args)
			{
				disposable2 = brush.RegisterDisposablePropertyChangedCallback(OnInnerAddCallbackBrushChanged);
			}

			brush.Color = Colors.Red;

			disposable?.Dispose();
			disposable2?.Dispose();
		}

		private void OnInnerAddCallbackBrushChanged(ManagedWeakReference instance, DependencyProperty property, DependencyPropertyChangedEventArgs args)
		{
			Assert.Fail();
		}

		[TestMethod]
		public void When_RemoveCallback_OnPropertyChanged()
		{
			var brush = new SolidColorBrush();
			IDisposable disposable = null;
			IDisposable disposable2 = null;
			disposable = brush.RegisterDisposablePropertyChangedCallback(OnBrushChanged);
			disposable2 = brush.RegisterDisposablePropertyChangedCallback(OnInnerRemoveCallbackBrushChanged);

			void OnBrushChanged(ManagedWeakReference instance, DependencyProperty property, DependencyPropertyChangedEventArgs args)
			{
				disposable2.Dispose();
			}

			Action act = () => brush.Color = Colors.Red;
			act.Should().NotThrow();

			disposable?.Dispose();
			disposable2?.Dispose();
		}

		private void OnInnerRemoveCallbackBrushChanged(ManagedWeakReference instance, DependencyProperty property, DependencyPropertyChangedEventArgs args)
		{
		}

		[TestMethod]
		public void When_AddParentChanged_OnParentChanged()
		{
			var firstParent = new Microsoft.UI.Xaml.Controls.Border();
			var secondParent = new Microsoft.UI.Xaml.Controls.Border();
			var border = new Microsoft.UI.Xaml.Controls.Border();
			firstParent.Child = border;

			IDisposable disposable = null;
			IDisposable disposable2 = null;
			disposable = border.RegisterParentChangedCallback(1, OnParentChangedCallback);
			void OnParentChangedCallback(object instance, object key, DependencyObjectParentChangedEventArgs args)
			{
				disposable2 = border.RegisterParentChangedCallback(2, OnInnerAddParentChangedCallback);
			}

			firstParent.Child = null;

			disposable?.Dispose();
			disposable2?.Dispose();
		}

		private void OnInnerAddParentChangedCallback(object instance, object key, DependencyObjectParentChangedEventArgs args)
		{
			Assert.Fail();
		}

		[TestMethod]
		public void When_RemoveParentChanged_OnParentChanged()
		{
			var firstParent = new Microsoft.UI.Xaml.Controls.Border();
			var secondParent = new Microsoft.UI.Xaml.Controls.Border();
			var border = new Microsoft.UI.Xaml.Controls.Border();
			firstParent.Child = border;
			IDisposable disposable = null;
			IDisposable disposable2 = null;
			disposable = border.RegisterParentChangedCallback(1, OnParentChangedCallback);
			disposable2 = border.RegisterParentChangedCallback(2, OnInnerAddParentChangedCallback);
			void OnParentChangedCallback(object instance, object key, DependencyObjectParentChangedEventArgs args)
			{
				disposable2.Dispose();
			}

			Action act = () => firstParent.Child = null;
			act.Should().NotThrow();

			disposable?.Dispose();
			disposable2?.Dispose();
		}

		private void OnInnerRemoveParentChangedCallback(object instance, object key, DependencyObjectParentChangedEventArgs args)
		{
		}

		[TestMethod]
		public void When_NullablePropertyBinding()
		{
			var SUT = new Microsoft.UI.Xaml.Controls.Border();
			SUT.Tag = new NullablePropertyOwner() { MyNullable = 42 };

			var o2 = new Microsoft.UI.Xaml.Controls.Border();
			o2.SetBinding(
				Microsoft.UI.Xaml.Controls.Border.TagProperty,
				new Binding()
				{
					Path = "Tag.MyNullable.Value",
					CompiledSource = SUT
				}
			);

			o2.ApplyXBind();

			Assert.AreEqual(42, o2.Tag);
		}

		[TestMethod]
		public void When_NullableStructRecordPropertyBinding()
		{
			var SUT = new Microsoft.UI.Xaml.Controls.Border();
			var propertyOwner = new NullableStructRecordPropertyOwner()
			{
				MyProperty = null
			};
			SUT.Tag = propertyOwner;

			var o2 = new Microsoft.UI.Xaml.Controls.Border();
			o2.SetBinding(
				Microsoft.UI.Xaml.Controls.Border.TagProperty,
				new Binding()
				{
					Path = "Tag.MyProperty.Value.OtherProperty",
					Mode = BindingMode.OneWay,
					CompiledSource = SUT
				}
			);

			o2.ApplyXBind();

			Assert.IsNull(o2.Tag);

			propertyOwner.MyProperty
				= new NullableStructRecordPropertyOwner.MyRecord("42");

			Assert.AreEqual("42", o2.Tag);
		}

		[TestMethod]
		public void When_StructRecordWithValuePropertyBinding()
		{
			var SUT = new Microsoft.UI.Xaml.Controls.Border();
			var propertyOwner = new StructRecordWithValuePropertyOwner()
			{
				MyProperty = new StructRecordWithValuePropertyOwner.MyRecord()
			};
			SUT.Tag = propertyOwner;

			var o2 = new Microsoft.UI.Xaml.Controls.Border();
			o2.SetBinding(
				Microsoft.UI.Xaml.Controls.Border.TagProperty,
				new Binding()
				{
					Path = "Tag.MyProperty.Value",
					Mode = BindingMode.OneWay,
					CompiledSource = SUT
				}
			);

			o2.ApplyXBind();

			Assert.IsNull(o2.Tag);

			propertyOwner.MyProperty
				= new StructRecordWithValuePropertyOwner.MyRecord("42");

			Assert.AreEqual("42", o2.Tag);
		}

		[TestMethod]
		public void When_DataContext_Changing()
		{
			var SUT = new NullablePropertyOwner();
			var datacontext1 = new NullablePropertyOwner { MyNullable = 42 };
			var datacontext2 = new NullablePropertyOwner { MyNullable = 42 };
			var datacontext3 = new NullablePropertyOwner { MyNullable = 84 };

			var values = new List<object>();

			SUT.MyNullableChanged += (snd, evt) => values.Add(evt.NewValue);

			SUT.SetBinding(
				NullablePropertyOwner.MyNullableProperty,
				new Binding()
				{
					Path = "MyNullable"
				}
			);

			SUT.DataContext = datacontext1;
			values.Count.Should().Be(1);
			values.Last().Should().Be(42);

			SUT.DataContext = datacontext2;
			values.Count.Should().Be(1); // Here we ensure we're not receiving a default value, still no changes

			SUT.DataContext = datacontext3;
			values.Count.Should().Be(2);
			values.Last().Should().Be(84);

			SUT.DataContext = null;
			values.Count.Should().Be(3);
			values.Last().Should().Be(null);

			var parent = new Border { Child = SUT };

			parent.DataContext = datacontext1;
			values.Count.Should().Be(3);

			SUT.DataContext = DependencyProperty.UnsetValue; // Propagate the datacontext from parent
			values.Count.Should().Be(4);
			values.Last().Should().Be(42);
		}

		[TestMethod]
		public void When_Set_Within_Style_Application()
		{
			var app = UnitTestsApp.App.EnsureApplication();

			var button = new Button();

			using var r = button.RegisterDisposablePropertyChangedCallback(
				Control.PaddingProperty,
				(o, e) =>
				{
					e.BypassesPropagation.Should().BeFalse();
					e.NewPrecedence.Should().Be(DependencyPropertyValuePrecedences.BuiltInStyle);
					button.Content = "Frogurt";
				});

			using var _ = new AssertionScope();

			app.HostView.Children.Add(button); // Causes default style to be applied

			button.ReadLocalValue(Button.ContentProperty).Should().Be("Frogurt");
		}

		[TestMethod]
		public void When_Set_Style_Property()
		{
			var style = new Style();
			style.Setters.Add(new Setter(Border.BorderThicknessProperty, 10d));

			var sut = new Border { BorderThickness = new Thickness(100d) };

			// Local value is 100d
			sut.BorderThickness.Should().Be(new Thickness(100d), "Before applying style");

			sut.Style = style;

			// Local value should stay 100d
			sut.BorderThickness.Should().Be(new Thickness(100d), "After applying style");

			sut.ClearValue(Border.BorderThicknessProperty);

			// Local value is cleared, fallback to style value
			sut.BorderThickness.Should().Be(new Thickness(10d), "After removing local value");
		}

		[TestMethod]
		public void When_Set_Style_Property_PrecedenceInContext()
		{
			var style = new Style();
			style.Setters.Add(new Setter(Border.BorderThicknessProperty, 10d));

			var sut = new Border { BorderThickness = new Thickness(100d) };

			using var registration1 = sut.RegisterDisposablePropertyChangedCallback(
				Border.BorderThicknessProperty,
				(dependencyObject, args) =>
				{
					sut.Tag = args.NewPrecedence;
				});

			using var registration2 = sut.RegisterDisposablePropertyChangedCallback(
				FrameworkElement.TagProperty,
				(dependencyObject, args) =>
				{
					args.NewPrecedence.Should().Be(DependencyPropertyValuePrecedences.Local);
					args.NewValue.Should().Be(DependencyPropertyValuePrecedences.Style);
				});

			using var _ = new AssertionScope();

			// Local value is 100d
			sut.BorderThickness.Should().Be(new Thickness(100d), "Before applying style");
			sut.Tag.Should().BeNull("After applying style");

			sut.Style = style;

			// Local value should stay 100d
			sut.BorderThickness.Should().Be(new Thickness(100d), "After applying style");

			sut.ClearValue(Border.BorderThicknessProperty);

			// Local value is cleared, fallback to style value
			sut.BorderThickness.Should().Be(new Thickness(10d), "After removing local value");
			sut.Tag.Should().Be(DependencyPropertyValuePrecedences.Style, "After applying style");

			registration2.Dispose();

			sut.ClearValue(Border.StyleProperty);

			sut.BorderThickness.Should().Be(default(Thickness), "After removing style");
			sut.Tag.Should().Be(DependencyPropertyValuePrecedences.DefaultValue, "After removing style");
		}

		[TestMethod]
		public void When_Set_Style_MultipleProperty()
		{
			var style = new Style();
			style.Setters.Add(new Setter(Border.BorderThicknessProperty, 10d));

			var sut = new Border { BorderThickness = new Thickness(100d) };

			// Local value is 100d
			sut.BorderThickness.Should().Be(new Thickness(100d), "Before applying style");

			sut.Style = style;

			// Local value should stay 100d
			sut.BorderThickness.Should().Be(new Thickness(100d), "After applying style");

			sut.ClearValue(Border.BorderThicknessProperty);

			// Local value is cleared, fallback to style value
			sut.BorderThickness.Should().Be(new Thickness(10d), "After removing local value");
		}

		[TestMethod]
		public void When_Set_Style_Property_PrecedenceInContext_No_Local()
		{
			var style = new Style();
			style.Setters.Add(new Setter(Border.BorderThicknessProperty, 10d));

			var sut = new Border { /*Don't set local BorderThickness*/ };

			using var registration1 = sut.RegisterDisposablePropertyChangedCallback(
				Border.BorderThicknessProperty,
				(dependencyObject, args) =>
				{
					sut.Tag = args.NewPrecedence;
				});

			using var registration2 = sut.RegisterDisposablePropertyChangedCallback(
				FrameworkElement.TagProperty,
				(dependencyObject, args) =>
				{
					args.NewPrecedence.Should().Be(DependencyPropertyValuePrecedences.Local);
					args.NewValue.Should().Be(DependencyPropertyValuePrecedences.Style);
				});

			using var _ = new AssertionScope();

			sut.Tag.Should().BeNull("Before applying style");

			sut.Style = style;
		}

		[TestMethod]
		public void When_Set_Style_Property_FromCallback_PrecedenceInContext_No_Local()
		{
			var style = new Style();
			style.Setters.Add(new Setter(Border.BorderThicknessProperty, 10d));

			var sut = new Border { /*Don't set local BorderThickness*/ };

			using var registration1 = sut.RegisterDisposablePropertyChangedCallback(
				FrameworkElement.TagProperty,
				(dependencyObject, args) =>
				{
					args.NewPrecedence.Should().Be(DependencyPropertyValuePrecedences.Local, "Tag property");
					sut.Style = args.NewValue as Style;
				});

			using var registration2 = sut.RegisterDisposablePropertyChangedCallback(
				Border.BorderThicknessProperty,
				(dependencyObject, args) =>
				{
					args.NewPrecedence.Should().Be(DependencyPropertyValuePrecedences.Style);
					args.NewValue.Should().Be(new Thickness(10d));
					sut.Child = new Rectangle();
				});

			using var registration3 = sut.RegisterDisposablePropertyChangedCallback(
				Border.ChildProperty,
				(dependencyObject, args) =>
				{
					args.NewPrecedence.Should().Be(DependencyPropertyValuePrecedences.Local, "ChildProperty");
					args.NewValue.Should().BeOfType<Rectangle>();
				});

			using var _ = new AssertionScope();

			sut.Tag.Should().BeNull("Before applying style");

			sut.Tag = style;
		}

		[TestMethod]
		public void When_Callback_And_Changed_With_Binding()
		{
			var source = new ChangedCallbackOrderElement();
			var target = new ChangedCallbackOrderElement();
			var binding = new Binding()
			{
				Source = target,
				Path = new PropertyPath("Test"),
				Mode = BindingMode.TwoWay
			};
			source.SetBinding(ChangedCallbackOrderElement.TestProperty, binding);

			int order = 0;

			void OnSourceChanged(object s, object e)
			{
				order++;
				Assert.IsTrue(source.Test);
				Assert.IsFalse(target.Test);
				Assert.AreEqual(1, order);
			}

			void OnTargetChanged(object s, object e)
			{
				order++;
				Assert.IsTrue(source.Test);
				Assert.IsTrue(target.Test);
				Assert.AreEqual(2, order);
			}

			void OnTargetCallback(object s, object e)
			{
				order++;
				Assert.IsTrue(source.Test);
				Assert.IsTrue(target.Test);
				Assert.AreEqual(3, order);
			}

			void OnSourceCallback(object s, object e)
			{
				order++;
				Assert.IsTrue(source.Test);
				Assert.IsTrue(target.Test);
				Assert.AreEqual(4, order);
			}

			source.TestCallback += OnSourceCallback;
			target.TestCallback += OnTargetCallback;
			source.TestChanged += OnSourceChanged;
			target.TestChanged += OnTargetChanged;

			source.Test = true;
		}

		[TestMethod]
		public void When_Set_With_Both_Style_And_LocalValue()
		{
			var style = new Style { TargetType = typeof(MyDependencyObject) };
			style.Setters.Add(new Setter { Property = MyDependencyObject.PropAProperty, Value = "StyleValue" });
			style.Setters.Add(new Setter { Property = MyDependencyObject.PropBProperty, Value = "StyleValueForB" });

			var sut = new MyDependencyObject { PropA = "LocalValue" };

			sut.PropA.Should().Be("LocalValue");
			sut.PropB.Should().Be("LocalValue");

			sut.ClearValue(MyDependencyObject.PropBProperty);
			sut.PropB.Should().Be(null);

			sut.Style = style;

			// Here the callback of PropA should not be called, so PropB should be on the Style value
			sut.PropA.Should().Be("LocalValue");
			sut.PropB.Should().Be("StyleValueForB");

			sut.ClearValue(MyDependencyObject.PropBProperty);
			sut.PropB.Should().Be("StyleValueForB");

			sut.ClearValue(MyDependencyObject.PropAProperty);

			sut.PropA.Should().Be("StyleValue");
			sut.PropB.Should().Be("StyleValue");

			sut.ClearValue(MyDependencyObject.PropAProperty);
			sut.PropA.Should().Be("StyleValue");
			sut.ClearValue(MyDependencyObject.PropBProperty);
			sut.PropB.Should().Be("StyleValueForB");

			sut.ClearValue(FrameworkElement.StyleProperty);

			sut.PropA.Should().Be(null);
			sut.PropB.Should().Be(null);
		}

		[TestMethod]
		public void When_DefaultValueOverride()
		{
			var SUT = new MyDependencyObjectWithDefaultValueOverride();
			Assert.AreEqual(42, SUT.GetValue(MyDependencyObjectWithDefaultValueOverride.MyPropertyProperty));
		}

		[TestMethod]
		public void When_FastLocal_Promoted()
		{
			FastLocalTestObject SUT = new();

			WeakReference DoWork()
			{
				object instance = new();
				var wr = new WeakReference(instance);
				SUT.MyProperty = instance;

				// Promote to full dependencypropertydetails stack, which
				// should clear the fast local field.
				SUT.SetValue(FastLocalTestObject.MyPropertyProperty, new object(), DependencyPropertyValuePrecedences.Animations);

				// Clear the precedence to restore the local value
				SUT.ClearValue(FastLocalTestObject.MyPropertyProperty, DependencyPropertyValuePrecedences.Animations);

				// Reset the local value
				SUT.MyProperty = null;
				instance = null;

				return wr;
			}

			var wr = DoWork();

			int rounds = 0;
			do
			{
				GC.Collect(2);
				GC.WaitForPendingFinalizers();
				Thread.Sleep(10);
			} while (wr.IsAlive && rounds++ < 3);

			Assert.IsFalse(wr.IsAlive);
		}

		private class MyDependencyObject : FrameworkElement
		{
			internal static readonly DependencyProperty PropAProperty = DependencyProperty.Register(
				"PropA", typeof(string), typeof(MyDependencyObject), new PropertyMetadata(default(string), OnPropAChanged));

			private static void OnPropAChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
			{
				(d as MyDependencyObject).PropB = e.NewValue as string; // should assign using a kind a "local" precedence
			}

			internal string PropA
			{
				get { return (string)GetValue(PropAProperty); }
				set { SetValue(PropAProperty, value); }
			}

			public static readonly DependencyProperty PropBProperty = DependencyProperty.Register(
				"PropB", typeof(string), typeof(MyDependencyObject), new PropertyMetadata(default(string)));

			public string PropB
			{
				get { return (string)GetValue(PropBProperty); }
				set { SetValue(PropBProperty, value); }
			}
		}

	}

	#region DependencyObjects

	partial class MockDependencyObject : FrameworkElement
	{

	}

	partial class ConcurrentRegistrationObject : DependencyObject
	{
	}

	partial class MockDependencyObject2 : MockDependencyObject
	{

	}

	partial class SimpleDependencyObject1 : DependencyObject
	{
		public SimpleDependencyObject1() { }

		public static readonly DependencyProperty MyPropertyProperty =
			DependencyProperty.Register("MyProperty", typeof(string), typeof(SimpleDependencyObject1),
				new PropertyMetadata(
					"default1",
					(s, e) =>
					{
						(s as SimpleDependencyObject1).PropertyChangedCallbacks.Add("changed1: " + e.NewValue);
						(s as SimpleDependencyObject1).ChangedCallbackCount++;
					}
				)
			);

		public List<string> PropertyChangedCallbacks = new List<string>();
		public int ChangedCallbackCount { get; set; } = 0;
	}


	partial class MyDependencyObject1 : DependencyObject
	{
		public MyDependencyObject1() { }

		public static readonly DependencyProperty MyPropertyProperty =
			DependencyProperty.Register("MyProperty", typeof(string), typeof(MyDependencyObject1),
				new PropertyMetadata(
					"default1",
					(s, e) => { (s as MyDependencyObject1).PropertyChangedCallbacks.Add("changed1: " + e.NewValue); },
					(s, baseValue, _) => { (s as MyDependencyObject1).CoerceValueCallbackCount++; return "coercion1: " + baseValue; }
				)
			);

		public List<string> PropertyChangedCallbacks = new List<string>();
		public int CoerceValueCallbackCount { get; set; } = 0;
	}

	partial class NullablePropertyOwner : FrameworkElement
	{

		#region MyNullable DependencyProperty

		public int? MyNullable
		{
			get { return (int?)GetValue(MyNullableProperty); }
			set { SetValue(MyNullableProperty, value); }
		}

		// Using a DependencyProperty as the backing store for MyNullable.  This enables animation, styling, binding, etc...
		public static readonly DependencyProperty MyNullableProperty =
			DependencyProperty.Register(
				"MyNullable",
				typeof(int?),
				typeof(NullablePropertyOwner),
				new PropertyMetadata(
					null,
					(s, e) => ((NullablePropertyOwner)s)?.OnMyNullableChanged(e)
				)
			);


		private void OnMyNullableChanged(DependencyPropertyChangedEventArgs e)
		{
			MyNullableChanged?.Invoke(this, e);
		}

		internal event EventHandler<DependencyPropertyChangedEventArgs> MyNullableChanged;

		#endregion

	}

	partial class NullableStructRecordPropertyOwner : FrameworkElement
	{
		public MyRecord? MyProperty
		{
			get => (MyRecord?)GetValue(MyPropertyProperty);
			set => SetValue(MyPropertyProperty, value);
		}

		public static readonly DependencyProperty MyPropertyProperty =
			DependencyProperty.Register(
				nameof(MyProperty),
				typeof(MyRecord?),
				typeof(NullableStructRecordPropertyOwner),
				new PropertyMetadata(null, DataReady));

		private static void DataReady(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
		{

		}

		public readonly record struct MyRecord(string OtherProperty);
	}

	partial class StructRecordWithValuePropertyOwner : FrameworkElement
	{
		public MyRecord MyProperty
		{
			get => (MyRecord)GetValue(MyPropertyProperty);
			set => SetValue(MyPropertyProperty, value);
		}

		public static readonly DependencyProperty MyPropertyProperty =
			DependencyProperty.Register(
				nameof(MyProperty),
				typeof(MyRecord),
				typeof(StructRecordWithValuePropertyOwner),
				new PropertyMetadata(null, DataReady));

		private static void DataReady(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
		{

		}

		public readonly record struct MyRecord(string Value);
	}

	partial class MyDependencyObjectWithDefaultValueOverride : FrameworkElement
	{
		public MyDependencyObjectWithDefaultValueOverride()
		{
		}

		internal override bool GetDefaultValue2(DependencyProperty property, out object defaultValue)
		{
			if (property == MyPropertyProperty)
			{
				defaultValue = 42;

				return true;
			}

			return base.GetDefaultValue2(property, out defaultValue);
		}

		public int MyProperty
		{
			get { return (int)GetValue(MyPropertyProperty); }
			set { SetValue(MyPropertyProperty, value); }
		}

		// Using a DependencyProperty as the backing store for MyProperty.  This enables animation, styling, binding, etc...
		public static readonly DependencyProperty MyPropertyProperty =
			DependencyProperty.Register("MyProperty", typeof(int), typeof(MyDependencyObjectWithDefaultValueOverride), new PropertyMetadata(0));

	}

	internal class ChangedCallbackOrderElement : FrameworkElement
	{
		public ChangedCallbackOrderElement()
		{
			this.RegisterPropertyChangedCallback(TestProperty, OnTestCallback);
		}

		public event EventHandler TestChanged;
		public event EventHandler TestCallback;

		public bool Test
		{
			get => (bool)GetValue(TestProperty);
			set => SetValue(TestProperty, value);
		}

		public static readonly DependencyProperty TestProperty =
			DependencyProperty.Register(
				nameof(Test),
				typeof(bool),
				typeof(ChangedCallbackOrderElement),
				new PropertyMetadata(false, OnTestChanged));

		private static void OnTestChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var custom = (ChangedCallbackOrderElement)d;
			custom.TestChanged?.Invoke(custom, null);
		}

		private void OnTestCallback(DependencyObject sender, DependencyProperty dp)
		{
			TestCallback?.Invoke(this, null);
		}
	}

	internal partial class FastLocalTestObject : DependencyObject
	{
		public object MyProperty
		{
			get { return (object)GetValue(MyPropertyProperty); }
			set { SetValue(MyPropertyProperty, value); }
		}

		// Using a DependencyProperty as the backing store for MyProperty.  This enables animation, styling, binding, etc...
		public static readonly DependencyProperty MyPropertyProperty =
			DependencyProperty.Register("MyProperty", typeof(object), typeof(FastLocalTestObject), new PropertyMetadata(null));
	}

	#endregion
}
