#nullable enable
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.UI.Core;
using Windows.UI.Input.Preview.Injection;

namespace Uno.UI.Tests.Windows_UI_Input;

[UITestClass]
public class Given_InputInjector_FrameId
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26163")]
	public void When_Touch_Frames_Injected_Then_FrameId_Advances_And_Is_Non_Zero()
		=> InputInjectorTestThread.Run(() =>
		{
			var target = new RecordingTarget();
			InputInjector.SetTargetForCurrentThread(target);
			var injector = InputInjector.TryCreate();
			Assert.IsNotNull(injector);

			injector!.InjectTouchInput(new[]
			{
				CreateTouch(InjectedInputPointerOptions.PointerDown | InjectedInputPointerOptions.InContact),
				CreateTouch(InjectedInputPointerOptions.InContact),
				CreateTouch(InjectedInputPointerOptions.PointerUp),
			});

			AssertFrameIdsAdvance(target.UpdatedFrameIds);
			Assert.IsTrue(target.Timestamps.TrueForAll(t => t == target.Timestamps[0]), "Frames must keep the same timestamp");
		});

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26163")]
	public void When_Pen_Frames_Injected_Then_FrameId_Advances_And_Is_Non_Zero()
		=> InputInjectorTestThread.Run(() =>
		{
			var target = new RecordingTarget();
			InputInjector.SetTargetForCurrentThread(target);
			var injector = InputInjector.TryCreate();
			Assert.IsNotNull(injector);

			injector!.InjectPenInput(CreatePen(InjectedInputPointerOptions.PointerDown | InjectedInputPointerOptions.InContact));
			injector.InjectPenInput(CreatePen(InjectedInputPointerOptions.InContact));
			injector.InjectPenInput(CreatePen(InjectedInputPointerOptions.PointerUp));

			AssertFrameIdsAdvance(target.UpdatedFrameIds);
		});

	private static void AssertFrameIdsAdvance(List<uint> ids)
	{
		Assert.AreEqual(3, ids.Count);
		var isAdvancing = ids[0] > 0 && ids[1] > ids[0] && ids[2] > ids[1];
		Assert.IsTrue(isAdvancing, $"FrameIds {string.Join(", ", ids)} must be non-zero and strictly increasing");
	}

	private static InjectedInputTouchInfo CreateTouch(InjectedInputPointerOptions options)
		=> new()
		{
			PointerInfo = new()
			{
				PointerId = 1,
				PointerOptions = options,
			},
		};

	private static InjectedInputPenInfo CreatePen(InjectedInputPointerOptions options)
		=> new()
		{
			PointerInfo = new()
			{
				PointerId = 1,
				PointerOptions = options,
			},
		};

	private sealed class RecordingTarget : IInputInjectorTarget
	{
		public List<uint> UpdatedFrameIds { get; } = new();

		public List<ulong> Timestamps { get; } = new();

		public bool IsActive => true;

		public bool IsVisible => true;

		public void InjectPointerAdded(PointerEventArgs args) { }

		public void InjectPointerUpdated(PointerEventArgs args)
		{
			UpdatedFrameIds.Add(args.CurrentPoint.FrameId);
			Timestamps.Add(args.CurrentPoint.Timestamp);
		}

		public void InjectPointerRemoved(PointerEventArgs args) { }

		public void InjectKeyDown(KeyEventArgs args) { }

		public void InjectKeyUp(KeyEventArgs args) { }
	}
}
