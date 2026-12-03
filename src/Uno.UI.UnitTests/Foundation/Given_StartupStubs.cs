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
		}

		[TestMethod]
		public void When_LaunchActivatedEventArgs_User()
		{
			var args = new Microsoft.UI.Xaml.LaunchActivatedEventArgs(ActivationKind.Launch, "");
			var user = args.UWPLaunchActivatedEventArgs.User;

			Assert.IsNotNull(user);
			Assert.IsTrue(ulong.TryParse(user.NonRoamableId, out _), "NonRoamableId should be numeric");
			Assert.AreEqual(user.NonRoamableId, args.UWPLaunchActivatedEventArgs.User.NonRoamableId);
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
			Assert.AreSame(user, all[0]);

			Assert.AreEqual(1, (await User.FindAllAsync(UserType.LocalUser)).Count);
			Assert.AreEqual(0, (await User.FindAllAsync(UserType.RemoteUser)).Count);
			Assert.AreEqual(0, (await User.FindAllAsync(UserType.LocalUser, UserAuthenticationStatus.Unauthenticated)).Count);
		}

		[TestMethod]
		public void When_User_GetFromId()
		{
			var user = new Microsoft.UI.Xaml.LaunchActivatedEventArgs(ActivationKind.Launch, "").UWPLaunchActivatedEventArgs.User;

			Assert.AreSame(user, User.GetFromId(user.NonRoamableId));
			Assert.IsNull(User.GetFromId("unknown"));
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
			Assert.IsFalse(new LoggingChannel("test").Enabled);
		}
	}
}
