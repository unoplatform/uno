#nullable enable

using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Storage.Streams;

namespace Uno.UI.RuntimeTests.Tests.Windows_Storage.Streams;

[TestClass]
public class Given_RandomAccessStreamOverStream
{
	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27226")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	public async Task When_CloneStream_Then_UsesLiveFile(bool openThroughReference)
	{
		var path = Path.GetTempFileName();
		try
		{
			var file = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
			using var stream = file.AsRandomAccessStream();
			file.WriteByte(1);

			using var clone = openThroughReference
				? await RandomAccessStreamReference.CreateFromStream(stream).OpenReadAsync()
				: stream.CloneStream();
			Assert.AreEqual(0ul, clone.Position);
			Assert.AreEqual(1ul, stream.Position);
			Assert.AreEqual(1ul, clone.Size);

			file.WriteByte(2);
			file.Flush();
			Assert.AreEqual(2ul, clone.Size);
			Assert.AreEqual(1, clone.AsStream().ReadByte());
			Assert.AreEqual(2, clone.AsStream().ReadByte());
			Assert.AreEqual(2ul, stream.Position);
		}
		finally
		{
			File.Delete(path);
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27226")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	public void When_CloneStream_Then_SeesFlushedOverwrite()
	{
		var path = Path.GetTempFileName();
		try
		{
			var file = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
			using var stream = file.AsRandomAccessStream();
			file.WriteByte(1);
			file.WriteByte(2);
			using var clone = stream.CloneStream();
			var cloneStream = clone.AsStream();

			Assert.AreEqual(1, cloneStream.ReadByte());
			file.Position = 1;
			file.WriteByte(3);
			file.Flush();
			Assert.AreEqual(3, cloneStream.ReadByte());
		}
		finally
		{
			File.Delete(path);
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27226")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaX11 | RuntimeTestPlatforms.SkiaWayland | RuntimeTestPlatforms.SkiaFrameBuffer)]
	public void When_CloneStream_Of_Replaced_File_Then_ReadsOriginal()
	{
		var path = Path.GetTempFileName();
		var replacementPath = Path.GetTempFileName();
		try
		{
			File.WriteAllBytes(path, new byte[] { 1 });
			File.WriteAllBytes(replacementPath, new byte[] { 2 });
			var file = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
			using var stream = file.AsRandomAccessStream();

			File.Move(replacementPath, path, overwrite: true);

			using var clone = stream.CloneStream();
			Assert.AreEqual(1, clone.AsStream().ReadByte());
		}
		finally
		{
			File.Delete(path);
			File.Delete(replacementPath);
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27226")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	public void When_CloneStream_Of_Unshared_File_Then_FallsBackToCopy()
	{
		var path = Path.GetTempFileName();
		try
		{
			File.WriteAllBytes(path, new byte[] { 7 });
			var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
			using var stream = file.AsRandomAccessStream();

			using var clone = stream.CloneStream();
			Assert.AreEqual(1ul, clone.Size);
			Assert.AreEqual(7, clone.AsStream().ReadByte());
		}
		finally
		{
			File.Delete(path);
		}
	}
}
