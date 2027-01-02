#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.Tests.DependencyPropertyTests;

[UITestClass]
[DoNotParallelize]
public class Given_DependencyProperty_CacheThreading
{
	private const int Iterations = 5_000;

	private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24433")]
	public void When_Registering_During_Lookups_Then_Lookups_Return_Their_Own_Property()
	{
		var first = Register(typeof(LookupOwner), "First");
		var second = Register(typeof(LookupOwner), "Second");

		// The registrations reuse the lookup key of the cache: a lookup must not see the key of a registration.
		var registration = Task.Run(() =>
		{
			for (var i = 0; i < Iterations; i++)
			{
				Register(typeof(UnrelatedOwner), $"Unrelated{i}");
			}
		});

		while (!registration.IsCompleted)
		{
			Assert.AreSame(first, DependencyProperty.GetProperty(typeof(LookupOwner), "First"));
			Assert.AreSame(second, DependencyProperty.GetProperty(typeof(LookupOwner), "Second"));
		}

		registration.GetAwaiter().GetResult();

		for (var i = 0; i < Iterations; i++)
		{
			Assert.AreEqual($"Unrelated{i}", DependencyProperty.GetProperty(typeof(UnrelatedOwner), $"Unrelated{i}")?.Name);
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24433")]
	public void When_Registered_During_Its_Own_Lookup_Then_Miss_Is_Not_Cached()
	{
		using var barrier = new Barrier(2);
		using var registrationFailed = new CancellationTokenSource();

		var registration = Task.Run(() =>
		{
			try
			{
				for (var i = 0; i < Iterations; i++)
				{
					Assert.IsTrue(barrier.SignalAndWait(_timeout));
					Register(typeof(RegisteredOwner), $"Registered{i}");
					Assert.IsTrue(barrier.SignalAndWait(_timeout));
				}
			}
			catch
			{
				// Releases the lookups right away, so that the test fails with this exception.
				registrationFailed.Cancel();
				throw;
			}
		});

		try
		{
			for (var i = 0; i < Iterations; i++)
			{
				var name = $"Registered{i}";
				Assert.IsTrue(barrier.SignalAndWait(_timeout, registrationFailed.Token));

				// Looks the property up until the registration is visible, or has ended without becoming visible.
				while (DependencyProperty.GetProperty(typeof(RegisteredOwner), name) is null
					&& barrier.ParticipantsRemaining == 2
					&& !registrationFailed.IsCancellationRequested)
				{
					Thread.SpinWait(1);
				}

				Assert.IsTrue(barrier.SignalAndWait(_timeout, registrationFailed.Token));

				Assert.IsNotNull(DependencyProperty.GetProperty(typeof(RegisteredOwner), name), $"The lookup cached a stale miss for {name}.");
			}
		}
		catch (OperationCanceledException)
		{
			// Rethrows the failure of the registration below.
		}

		registration.GetAwaiter().GetResult();
	}

	private static DependencyProperty Register(Type owner, string name)
		=> DependencyProperty.Register(name, typeof(int), owner, new PropertyMetadata(0));

	private sealed class LookupOwner
	{
	}

	private sealed class UnrelatedOwner
	{
	}

	private sealed class RegisteredOwner
	{
	}
}
