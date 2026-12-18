#nullable enable

using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.Storage.Internal;

namespace Uno.UI.Tests.Windows_Storage;

/// <summary>
/// Tests for <see cref="LauncherFileAccess"/>, which decides what the Android launcher file provider lets a camera app write.
/// </summary>
[UITestClass]
public class Given_LauncherFileAccess
{
	private const string Cache = "/data/user/0/app/cache";
	private const string CaptureFolder = Cache + "/CameraCapture";
	private const string Target = CaptureFolder + "/capture.jpg";

	[TestMethod]
	[DataRow("w")]
	[DataRow("wt")]
	[DataRow("rw")]
	[DataRow("rwt")]
	[DataRow("wa")]
	public void When_Writing_Capture_Target(string mode) =>
		Assert.AreEqual(Path.GetFullPath(Target), LauncherFileAccess.GetPathToOpen(Target, mode, CaptureFolder));

	[TestMethod]
	public void When_Capture_Folder_Has_Trailing_Separator() =>
		Assert.AreEqual(Path.GetFullPath(Target), LauncherFileAccess.GetPathToOpen(Target, "w", CaptureFolder + "/"));

	[TestMethod]
	[DataRow("w")]
	[DataRow("rw")]
	[DataRow("")]
	public void When_Writing_Other_File(string mode) =>
		Assert.IsNull(LauncherFileAccess.GetPathToOpen(Cache + "/other.jpg", mode, CaptureFolder));

	[TestMethod]
	public void When_Reading_Any_File() =>
		Assert.AreEqual(Path.GetFullPath(Cache + "/other.jpg"), LauncherFileAccess.GetPathToOpen(Cache + "/other.jpg", "r", CaptureFolder));

	[TestMethod]
	[DataRow(Target + "/../../other.jpg")]
	[DataRow(CaptureFolder + "/../../files/settings.json")]
	[DataRow(CaptureFolder + "/sub/capture.jpg")]
	[DataRow(Cache + "/CameraCapture2/capture.jpg")]
	[DataRow(Cache + "/cameracapture/capture.jpg")]
	[DataRow(Cache + "/CameraCapture.jpg")]
	[DataRow(CaptureFolder)]
	[DataRow(CaptureFolder + "/")]
	public void When_Path_Is_Not_Directly_In_Capture_Folder(string path) =>
		Assert.IsNull(LauncherFileAccess.GetPathToOpen(path, "w", CaptureFolder));

	[TestMethod]
	[DataRow(CaptureFolder + "/sub/../capture.jpg")]
	[DataRow(CaptureFolder + "/./capture.jpg")]
	[DataRow("/data/user/0/app//cache/CameraCapture/capture.jpg")]
	public void When_Path_Normalizes_To_Target(string path) =>
		// The normalized path is what gets opened, so it can only be the target itself.
		Assert.AreEqual(Path.GetFullPath(Target), LauncherFileAccess.GetPathToOpen(path, "w", CaptureFolder));
}
