#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.Foundation.Extensibility;
using Windows.Security.Credentials;

namespace Uno.UI.Tests.Windows_Security.Credentials;

/// <summary>
/// The expectations below were captured from the Windows implementation of
/// <c>Windows.Security.Credentials.PasswordVault</c> running in a desktop .NET app on Windows 11.
/// </summary>
[UITestClass]
public class Given_PasswordVault
{
	// HRESULT_FROM_WIN32(ERROR_NOT_FOUND), the HRESULT the Windows vault reports for a missing item.
	private const int ElementNotFound = unchecked((int)0x80070490);

	private static readonly TestPasswordVaultExtension Extension = new();

	[ClassInitialize]
	public static void InitializeClass(TestContext _)
		=> ApiExtensibility.Register(
			typeof(IPasswordVaultExtension),
			_ => Extension);

	[TestInitialize]
	public void Initialize()
		=> Extension.Reset();

	[TestMethod]
	public void When_CredentialIsAdded_Then_ItPersistsAcrossVaultInstances()
	{
		var firstVault = new PasswordVault();
		firstVault.Add(new PasswordCredential("repository", "user", "secret"));

		var secondVault = new PasswordVault();
		var credential = secondVault.Retrieve("REPOSITORY", "USER");

		Assert.AreEqual("secret", credential.Password);
	}

	[TestMethod]
	public void When_StaleVaultWrites_Then_ExistingCredentialsArePreserved()
	{
		var firstVault = new PasswordVault();
		var staleVault = new PasswordVault();
		firstVault.Add(new PasswordCredential("first", "user", "one"));

		staleVault.Add(new PasswordCredential("second", "user", "two"));

		var credentials = new PasswordVault().RetrieveAll();
		Assert.AreEqual(2, credentials.Count);
		Assert.AreEqual("one", credentials.Single(item => item.Resource == "first").Password);
		Assert.AreEqual("two", credentials.Single(item => item.Resource == "second").Password);
	}

	[TestMethod]
	public void When_AnotherVaultWrites_Then_ReadsObserveIt()
	{
		var reader = new PasswordVault();
		new PasswordVault().Add(new PasswordCredential("resource", "user", "secret"));

		Assert.AreEqual("secret", reader.Retrieve("resource", "user").Password);
		Assert.AreEqual(1, reader.RetrieveAll().Count);
		Assert.AreEqual(1, reader.FindAllByResource("resource").Count);
	}

	[TestMethod]
	public void When_VaultIsEmpty_Then_RetrieveAllReturnsEmpty()
		=> Assert.AreEqual(0, new PasswordVault().RetrieveAll().Count);

	[TestMethod]
	public void When_LookupIsPerformed_Then_CasingFollowsWindows()
	{
		var vault = new PasswordVault();
		vault.Add(new PasswordCredential("Resource", "User", "secret"));

		// Retrieve is case insensitive on both arguments.
		Assert.AreEqual("secret", vault.Retrieve("RESOURCE", "user").Password);

		// FindAllBy* are case sensitive.
		Assert.AreEqual(1, vault.FindAllByResource("Resource").Count);
		Assert.AreEqual(1, vault.FindAllByUserName("User").Count);
		Assert.AreEqual(ElementNotFound, Assert.ThrowsExactly<Exception>(() => vault.FindAllByResource("resource")).HResult);
		Assert.AreEqual(ElementNotFound, Assert.ThrowsExactly<Exception>(() => vault.FindAllByUserName("user")).HResult);
	}

	[TestMethod]
	public void When_CredentialIsMissing_Then_LookupsReportElementNotFound()
	{
		var vault = new PasswordVault();

		Assert.AreEqual(ElementNotFound, Assert.ThrowsExactly<Exception>(() => vault.Retrieve("missing", "user")).HResult);
		Assert.AreEqual(ElementNotFound, Assert.ThrowsExactly<Exception>(() => vault.FindAllByResource("missing")).HResult);
		Assert.AreEqual(ElementNotFound, Assert.ThrowsExactly<Exception>(() => vault.FindAllByUserName("missing")).HResult);
	}

	[TestMethod]
	public void When_RemovingAnAbsentCredential_Then_ItThrows()
	{
		var vault = new PasswordVault();
		vault.Add(new PasswordCredential("resource", "user", "secret"));

		var error = Assert.ThrowsExactly<Exception>(
			() => vault.Remove(new PasswordCredential("other", "user", "secret")));

		Assert.AreEqual(ElementNotFound, error.HResult);
		Assert.AreEqual(1, vault.RetrieveAll().Count);
	}

	[TestMethod]
	public void When_RemovingWithDifferentCasingAndPassword_Then_ItSucceeds()
	{
		var vault = new PasswordVault();
		vault.Add(new PasswordCredential("resource", "user", "secret"));

		vault.Remove(new PasswordCredential("RESOURCE", "USER", "not-the-password"));

		Assert.AreEqual(0, new PasswordVault().RetrieveAll().Count);
	}

	[TestMethod]
	public void When_ArgumentsAreInvalid_Then_ArgumentExceptionIsThrown()
	{
		var vault = new PasswordVault();

		Assert.ThrowsExactly<ArgumentException>(() => vault.Add(null!));
		Assert.ThrowsExactly<ArgumentException>(() => vault.Remove(null!));
		Assert.ThrowsExactly<ArgumentException>(() => vault.Retrieve(null!, "user"));
		Assert.ThrowsExactly<ArgumentException>(() => vault.Retrieve("", "user"));
		Assert.ThrowsExactly<ArgumentException>(() => vault.Retrieve("resource", null!));
		Assert.ThrowsExactly<ArgumentException>(() => vault.Retrieve("resource", ""));
		Assert.ThrowsExactly<ArgumentException>(() => vault.FindAllByResource(null!));
		Assert.ThrowsExactly<ArgumentException>(() => vault.FindAllByResource(""));
		Assert.ThrowsExactly<ArgumentException>(() => vault.FindAllByUserName(null!));
		Assert.ThrowsExactly<ArgumentException>(() => vault.FindAllByUserName(""));
	}

	[TestMethod]
	public void When_CustomPersisterRemovesAnAbsentCredential_Then_ItIsANoOp()
	{
		var vault = new CustomPersisterVault();
		vault.Add(new PasswordCredential("resource", "user", "secret"));

		vault.Remove(new PasswordCredential("other", "user", "secret"));

		Assert.AreEqual(1, vault.RetrieveAll().Count);
	}

	[TestMethod]
	public void When_CustomPersisterGetsEmptyArguments_Then_LookupsReportNoMatch()
	{
		var vault = new CustomPersisterVault();
		vault.Add(new PasswordCredential("resource", "user", "secret"));

		Assert.AreEqual(ElementNotFound, Assert.ThrowsExactly<Exception>(() => vault.Retrieve("", "user")).HResult);
		Assert.AreEqual(ElementNotFound, Assert.ThrowsExactly<Exception>(() => vault.Retrieve("resource", null!)).HResult);
		Assert.AreEqual(ElementNotFound, Assert.ThrowsExactly<Exception>(() => vault.FindAllByResource(null!)).HResult);
		Assert.AreEqual(ElementNotFound, Assert.ThrowsExactly<Exception>(() => vault.FindAllByUserName("")).HResult);
	}

	[TestMethod]
	public void When_UserNameCasingChanges_Then_TheEntryIsReplaced()
	{
		var vault = new PasswordVault();
		vault.Add(new PasswordCredential("resource", "user", "first"));

		vault.Add(new PasswordCredential("resource", "USER", "second"));

		var credentials = new PasswordVault().RetrieveAll();
		Assert.AreEqual(1, credentials.Count);
		Assert.AreEqual("USER", credentials[0].UserName);
		Assert.AreEqual("second", credentials[0].Password);
	}

	[TestMethod]
	public void When_PasswordIsUnchanged_Then_TheStoreIsNotRewritten()
	{
		var vault = new PasswordVault();
		vault.Add(new PasswordCredential("resource", "user", "secret"));
		var writes = Extension.WriteCount;

		vault.Add(new PasswordCredential("resource", "user", "secret"));

		Assert.AreEqual(writes, Extension.WriteCount);
	}

	[TestMethod]
	public void When_UnicodeSecretIsStored_Then_ItRoundTrips()
	{
		var vault = new PasswordVault();
		vault.Add(new PasswordCredential("r\u00e9source\ud83d\ude00", "\u00fcser", "p\u00e4ss\u4e2d\ud83d\ude00"));

		Assert.AreEqual(
			"p\u00e4ss\u4e2d\ud83d\ude00",
			new PasswordVault().Retrieve("r\u00e9source\ud83d\ude00", "\u00fcser").Password);
	}

	[TestMethod]
	public void When_PlatformStoreCannotBeRead_Then_ReadsAndWritesFailClosed()
	{
		Extension.ReadError = new InvalidOperationException("credential store unavailable");
		var vault = new PasswordVault();

		var error = Assert.ThrowsExactly<PasswordVaultUnavailableException>(() => vault.RetrieveAll());
		StringAssert.Contains(error.Message, "could not be read");
		Assert.IsNotNull(error.InnerException);

		Assert.ThrowsExactly<PasswordVaultUnavailableException>(
			() => vault.Add(new PasswordCredential("resource", "user", "secret")));
		Assert.AreEqual(0, Extension.WriteCount);
	}

	[TestMethod]
	[DataRow(new byte[] { 0x01, 0x00, 0x00, 0x00, 0x03, 0x61 }, DisplayName = "Truncated")]
	[DataRow(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, DisplayName = "Negative count")]
	[DataRow(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x2A }, DisplayName = "Trailing bytes")]
	public void When_StoredDataCannotBeParsed_Then_ReadsAndWritesFailClosed(byte[] data)
	{
		Extension.SetData(data);
		var vault = new PasswordVault();

		var error = Assert.ThrowsExactly<PasswordVaultUnavailableException>(() => vault.RetrieveAll());
		Assert.IsNotNull(error.InnerException);

		Assert.ThrowsExactly<PasswordVaultUnavailableException>(
			() => vault.Add(new PasswordCredential("resource", "user", "secret")));
		Assert.AreEqual(0, Extension.WriteCount);
	}

	[TestMethod]
	public void When_CustomPersisterDataCannotBeParsed_Then_TheVaultReadsAsEmpty()
		=> Assert.AreEqual(0, new CustomPersisterVault(new byte[] { 0x01, 0x00, 0x00, 0x00, 0x03, 0x61 }).RetrieveAll().Count);

	[TestMethod]
	public void When_PlatformStoreCannotBeWritten_Then_AddFailsClosed()
	{
		var vault = new PasswordVault();
		Extension.WriteError = new InvalidOperationException("credential store unavailable");

		var error = Assert.ThrowsExactly<PasswordVaultUnavailableException>(
			() => vault.Add(new PasswordCredential("resource", "user", "secret")));

		StringAssert.Contains(error.Message, "could not be written");
		Extension.WriteError = null;
		Assert.AreEqual(0, new PasswordVault().RetrieveAll().Count);
	}

	[TestMethod]
	public void When_SecretsCrossTheNativeBoundary_Then_TransientBuffersAreZeroed()
	{
		var vault = new PasswordVault();
		vault.Add(new PasswordCredential("resource", "user", "secret"));

		Assert.IsNotNull(Extension.LastWriteBuffer);
		CollectionAssert.AreEqual(new byte[Extension.LastWriteBuffer!.Length], Extension.LastWriteBuffer);

		_ = new PasswordVault().RetrieveAll();

		Assert.IsNotNull(Extension.LastReadBuffer);
		CollectionAssert.AreEqual(new byte[Extension.LastReadBuffer!.Length], Extension.LastReadBuffer);
	}

	[TestMethod]
	public void When_AWriterIsBusy_Then_ReadsDoNotWaitForIt()
	{
		new PasswordVault().Add(new PasswordCredential("resource", "user", "secret"));
		using var release = new ManualResetEventSlim();
		using var writerIsReading = Extension.BlockNextRead(release);

		var writer = Task.Run(() => new PasswordVault().Add(new PasswordCredential("other", "user", "secret")));
		try
		{
			Assert.IsTrue(writerIsReading.Wait(TimeSpan.FromSeconds(10)), "The writer never read the store.");

			var read = Task.Run(() => new PasswordVault().Retrieve("resource", "user"));
			Assert.IsTrue(read.Wait(TimeSpan.FromSeconds(10)), "The read waited for the busy writer.");
			Assert.AreEqual("secret", read.Result.Password);
		}
		finally
		{
			release.Set();
		}

		writer.GetAwaiter().GetResult();
		Assert.AreEqual(2, new PasswordVault().RetrieveAll().Count);
	}

	// A vault over a custom persister: like the Android and iOS ones, it keeps the Uno 7.x behavior.
	private sealed class CustomPersisterVault : PasswordVault
	{
		internal CustomPersisterVault(byte[]? data = null)
			: base(new MemoryPersister(data))
		{
		}

		private sealed class MemoryPersister : IPersister
		{
			private byte[]? _data;

			internal MemoryPersister(byte[]? data)
				=> _data = data;

			public bool TryOpenRead(out Stream inputStream)
			{
				inputStream = _data is null ? Stream.Null : new MemoryStream(_data, writable: false);
				return _data is not null;
			}

			public WriteTransaction OpenWrite(out Stream outputStream)
			{
				var stream = new MemoryStream();
				outputStream = stream;
				return new WriteTransaction(onCommit: () => _data = stream.ToArray());
			}
		}
	}

	private sealed class TestPasswordVaultExtension : IPasswordVaultExtension
	{
		private byte[]? _data;
		private ManualResetEventSlim? _nextReadRelease;
		private ManualResetEventSlim? _nextReadEntered;

		internal Exception? ReadError { get; set; }

		internal Exception? WriteError { get; set; }

		internal int WriteCount { get; private set; }

		internal byte[]? LastReadBuffer { get; private set; }

		internal byte[]? LastWriteBuffer { get; private set; }

		public byte[]? Read()
		{
			if (ReadError is not null)
			{
				throw ReadError;
			}

			if (Interlocked.Exchange(ref _nextReadRelease, null) is { } release)
			{
				_nextReadEntered!.Set();
				release.Wait();
			}

			return LastReadBuffer = _data?.ToArray();
		}

		public void Write(byte[] data)
		{
			LastWriteBuffer = data;

			if (WriteError is not null)
			{
				throw WriteError;
			}

			WriteCount++;
			_data = data.ToArray();
		}

		internal void SetData(byte[] data)
			=> _data = data.ToArray();

		// The next Read() signals the returned event, then waits for the release.
		internal ManualResetEventSlim BlockNextRead(ManualResetEventSlim release)
		{
			_nextReadEntered = new ManualResetEventSlim();
			_nextReadRelease = release;
			return _nextReadEntered;
		}

		internal void Reset()
		{
			_data = null;
			_nextReadRelease = null;
			_nextReadEntered = null;
			ReadError = null;
			WriteError = null;
			WriteCount = 0;
			LastReadBuffer = null;
			LastWriteBuffer = null;
		}
	}
}
