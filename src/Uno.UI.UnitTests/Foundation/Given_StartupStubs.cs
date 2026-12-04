using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;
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
		public async Task When_User_NonRoamableId()
		{
			var user = (await User.FindAllAsync())[0];

			Assert.IsTrue(ulong.TryParse(user.NonRoamableId, out _), "NonRoamableId should be numeric");
			Assert.AreNotEqual(Environment.UserName, user.NonRoamableId);
			Assert.AreEqual(user.NonRoamableId, (await User.FindAllAsync())[0].NonRoamableId);
		}

		[TestMethod]
		public async Task When_User_Sentinels()
		{
			var user = (await User.FindAllAsync())[0];

			Assert.AreEqual(UserType.LocalUser, user.Type);
			Assert.AreEqual(UserAuthenticationStatus.LocallyAuthenticated, user.AuthenticationStatus);
		}

		[TestMethod]
		public async Task When_User_FindAllAsync()
		{
			var all = await User.FindAllAsync();
			Assert.AreEqual(1, all.Count);
			Assert.AreSame(all[0], (await User.FindAllAsync())[0]);

			Assert.AreEqual(1, (await User.FindAllAsync(UserType.LocalUser)).Count);
			Assert.AreEqual(0, (await User.FindAllAsync(UserType.RemoteUser)).Count);
			Assert.AreEqual(0, (await User.FindAllAsync(UserType.LocalUser, UserAuthenticationStatus.Unauthenticated)).Count);
		}

		[TestMethod]
		public async Task When_User_GetFromId()
		{
			var user = (await User.FindAllAsync())[0];

			Assert.AreSame(user, User.GetFromId(user.NonRoamableId));
			Assert.IsNull(User.GetFromId("unknown"));
		}
	}
}
