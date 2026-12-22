using Uno.UI.RemoteControl.VS;
using IVsAsyncDisposable = Microsoft.VisualStudio.Threading.IAsyncDisposable;

namespace Uno.UI.RemoteControl.DevServer.Tests.Helpers;

[TestClass]
public class SimpleServiceProviderTests
{
	private readonly List<string> _disposed = [];

	[TestMethod]
	[Description("Each service must be fully disposed before the one registered earlier, whichever dispose contract it implements.")]
	public async Task When_Disposed_Then_ServicesAreAwaitedInReverseOrder()
	{
		var sut = new SimpleServiceProvider();
		sut.Register(new AsyncService(_disposed));
		sut.Register(new SyncService(_disposed));
		sut.Register(new VsAsyncService(_disposed));

		await sut.DisposeAsync();

		_disposed.Should().Equal(nameof(VsAsyncService), nameof(SyncService), nameof(AsyncService));
	}

	[TestMethod]
	public async Task When_ServiceFailsToDispose_Then_OthersAreStillDisposedAndErrorIsLogged()
	{
		var log = new RecordingVsLogger();
		var sut = new SimpleServiceProvider(log);
		sut.Register(new AsyncService(_disposed));
		sut.Register(new FailingService());
		sut.Register(new SyncService(_disposed));

		await sut.DisposeAsync();

		_disposed.Should().Equal(nameof(SyncService), nameof(AsyncService));
		log.Errors.Should().ContainSingle().Which.Should().Contain(nameof(FailingService));
	}

	[TestMethod]
	public async Task When_DisposedConcurrently_Then_ServicesAreDisposedOnce()
	{
		var sut = new SimpleServiceProvider();
		sut.Register(new AsyncService(_disposed));

		await Task.WhenAll(sut.DisposeAsync().AsTask(), sut.DisposeAsync().AsTask());

		_disposed.Should().Equal(nameof(AsyncService));
		sut.GetService(typeof(AsyncService)).Should().BeNull();
	}

	private sealed class AsyncService(List<string> disposed) : IAsyncDisposable
	{
		public async ValueTask DisposeAsync()
		{
			await Task.Delay(20);
			disposed.Add(nameof(AsyncService));
		}
	}

	private sealed class VsAsyncService(List<string> disposed) : IVsAsyncDisposable
	{
		public async Task DisposeAsync()
		{
			await Task.Delay(20);
			disposed.Add(nameof(VsAsyncService));
		}
	}

	private sealed class SyncService(List<string> disposed) : IDisposable
	{
		public void Dispose() => disposed.Add(nameof(SyncService));
	}

	private sealed class FailingService : IAsyncDisposable
	{
		public ValueTask DisposeAsync() => throw new InvalidOperationException("Expected failure");
	}
}
