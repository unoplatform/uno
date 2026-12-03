using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.UserActivities;
using Windows.Foundation;
using Windows.Foundation.Diagnostics;
using Windows.System;

namespace Uno.UI.Tests.Foundation
{
	[UITestClass]
	public class Given_StartupStubs
	{
		[TestMethod]
		public void When_SizeHelper_FromDimensions()
		{
			Assert.AreEqual(new Size(3, 4), SizeHelper.FromDimensions(3f, 4f));
		}

		[TestMethod]
		public void When_SizeHelper_Empty()
		{
			Assert.IsTrue(SizeHelper.GetIsEmpty(SizeHelper.Empty));
			Assert.IsFalse(SizeHelper.GetIsEmpty(new Size(0, 0)));
			Assert.AreEqual(double.NegativeInfinity, SizeHelper.Empty.Width);
			Assert.AreEqual(double.NegativeInfinity, SizeHelper.Empty.Height);
		}

		[TestMethod]
		public void When_SizeHelper_FromDimensions_NaN()
		{
			var nan = SizeHelper.FromDimensions(float.NaN, float.NaN);
			Assert.IsTrue(double.IsNaN(nan.Width));
			Assert.IsFalse(SizeHelper.GetIsEmpty(nan));
		}

		[TestMethod]
		public void When_LaunchActivatedEventArgs_User()
		{
			var args = new Microsoft.UI.Xaml.LaunchActivatedEventArgs(ActivationKind.Launch, "");
			var user = args.UWPLaunchActivatedEventArgs.User;

			Assert.IsNotNull(user);
			Assert.IsFalse(string.IsNullOrEmpty(user.NonRoamableId));
			Assert.AreEqual(user.NonRoamableId, args.UWPLaunchActivatedEventArgs.User.NonRoamableId);

			var other = new Microsoft.UI.Xaml.LaunchActivatedEventArgs(ActivationKind.Launch, "");
			Assert.AreEqual(user.NonRoamableId, other.UWPLaunchActivatedEventArgs.User.NonRoamableId, "every args should report the same user");
		}

		[TestMethod]
		public void When_User_NonRoamableId_IsAnOpaqueNumber()
		{
			var user = new Microsoft.UI.Xaml.LaunchActivatedEventArgs(ActivationKind.Launch, "").UWPLaunchActivatedEventArgs.User;

			// Uno-specific: a numeric hash, so that the OS user name is not exposed.
			Assert.IsTrue(ulong.TryParse(user.NonRoamableId, out _), "NonRoamableId should be numeric");
			Assert.AreNotEqual(Environment.UserName, user.NonRoamableId);
		}

		[TestMethod]
		public void When_User_Sentinels()
		{
			var user = new Microsoft.UI.Xaml.LaunchActivatedEventArgs(ActivationKind.Launch, "").UWPLaunchActivatedEventArgs.User;

			Assert.AreEqual(UserType.LocalUser, user.Type);
			Assert.AreEqual(UserAuthenticationStatus.LocallyAuthenticated, user.AuthenticationStatus);
		}

		[TestMethod]
		public async Task When_User_FindAllAsync()
		{
			var user = new Microsoft.UI.Xaml.LaunchActivatedEventArgs(ActivationKind.Launch, "").UWPLaunchActivatedEventArgs.User;

			var all = await User.FindAllAsync();
			Assert.AreEqual(1, all.Count);
			Assert.AreEqual(user.NonRoamableId, all[0].NonRoamableId);

			Assert.AreEqual(1, (await User.FindAllAsync(UserType.LocalUser)).Count);
			Assert.AreEqual(0, (await User.FindAllAsync(UserType.RemoteUser)).Count);
			Assert.AreEqual(0, (await User.FindAllAsync(UserType.LocalUser, UserAuthenticationStatus.Unauthenticated)).Count);
		}

		[TestMethod]
		public void When_User_GetFromId()
		{
			var user = new Microsoft.UI.Xaml.LaunchActivatedEventArgs(ActivationKind.Launch, "").UWPLaunchActivatedEventArgs.User;

			Assert.AreEqual(user.NonRoamableId, User.GetFromId(user.NonRoamableId)?.NonRoamableId);
			Assert.IsNull(User.GetFromId("unknown"));
		}

		[TestMethod]
		public void When_AppInstance_GetActivatedEventArgs_Data_WithUser()
		{
			var data = Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs().Data;

			var withUser = data as IActivatedEventArgsWithUser;
			Assert.IsNotNull(withUser, "a launch activation should be castable to IActivatedEventArgsWithUser");
			Assert.IsFalse(string.IsNullOrEmpty(withUser.User.NonRoamableId));
			Assert.AreEqual(User.GetFromId(withUser.User.NonRoamableId)?.NonRoamableId, withUser.User.NonRoamableId);
		}

		[TestMethod]
		public void When_UserActivityRequestManager_GetForCurrentView()
		{
			var manager = UserActivityRequestManager.GetForCurrentView();

			Assert.IsNotNull(manager);
			Assert.AreSame(manager, UserActivityRequestManager.GetForCurrentView());

			TypedEventHandler<UserActivityRequestManager, UserActivityRequestedEventArgs> handler = (s, e) => { };
			manager.UserActivityRequested += handler;
			manager.UserActivityRequested -= handler;
		}

		[TestMethod]
		public void When_LoggingChannel_Enabled()
		{
			using var channel = new LoggingChannel("test");
			Assert.IsFalse(channel.Enabled);
			Assert.IsFalse(channel.IsEnabled());
			Assert.IsFalse(channel.IsEnabled(LoggingLevel.Information));
			Assert.IsFalse(channel.IsEnabled(LoggingLevel.Information, 1));
		}
	}
}
