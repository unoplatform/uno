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
		public async Task When_User_NonRoamableId()
		{
			var user = (await User.FindAllAsync())[0];

			Assert.IsFalse(string.IsNullOrEmpty(user.NonRoamableId));
			Assert.AreEqual(user.NonRoamableId, (await User.FindAllAsync())[0].NonRoamableId);
		}

		[TestMethod]
		public async Task When_User_NonRoamableId_IsAnOpaqueNumber()
		{
			var user = (await User.FindAllAsync())[0];

			// Uno-specific: a numeric hash, so that the OS user name is not exposed.
			Assert.IsTrue(ulong.TryParse(user.NonRoamableId, out _), "NonRoamableId should be numeric");
			Assert.AreNotEqual(Environment.UserName, user.NonRoamableId);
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
			Assert.AreEqual(all[0].NonRoamableId, (await User.FindAllAsync())[0].NonRoamableId);

			Assert.AreEqual(1, (await User.FindAllAsync(UserType.LocalUser)).Count);
			Assert.AreEqual(0, (await User.FindAllAsync(UserType.RemoteUser)).Count);
			Assert.AreEqual(0, (await User.FindAllAsync(UserType.LocalUser, UserAuthenticationStatus.Unauthenticated)).Count);
		}

		[TestMethod]
		public async Task When_User_GetFromId()
		{
			var user = (await User.FindAllAsync())[0];

			Assert.AreEqual(user.NonRoamableId, User.GetFromId(user.NonRoamableId)?.NonRoamableId);
			Assert.IsNull(User.GetFromId("unknown"));
		}
	}
}
