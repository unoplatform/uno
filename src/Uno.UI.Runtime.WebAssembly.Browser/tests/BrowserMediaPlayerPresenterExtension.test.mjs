// Regression test for exitPictureInPicture (issue #27618).
// Runs the TypeScript source with a fake DOM; no browser is involved.
// Run: node src/Uno.UI.Runtime.WebAssembly.Browser/tests/BrowserMediaPlayerPresenterExtension.test.mjs

import { readFileSync } from "node:fs";
import { stripTypeScriptTypes } from "node:module";
import vm from "node:vm";

const source = readFileSync(
	new URL("../ts/Runtime/BrowserMediaPlayerPresenterExtension.ts", import.meta.url),
	"utf8"
);
const js = stripTypeScriptTypes(source, { mode: "transform" });

function createExtension(pictureInPictureElement, fullscreenElement) {
	const state = { exitPictureInPictureCalls: 0 };
	const video = { id: "video" };
	const otherVideo = { id: "other" };
	const sandbox = {
		Uno: {},
		WebAssemblyWindowWrapper: { getAssemblyExports: () => ({}) },
		document: {
			getElementById: id => (id === "video" ? video : id === "other" ? otherVideo : null),
			fullscreenElement,
			pictureInPictureElement: pictureInPictureElement === "video" ? video : pictureInPictureElement === "other" ? otherVideo : null,
			exitPictureInPicture() {
				state.exitPictureInPictureCalls++;
			},
			exitFullscreen() {},
		},
	};
	vm.runInNewContext(`${js}\nthis.Ext = Uno.UI.Runtime.BrowserMediaPlayerPresenterExtension;`, sandbox);
	return { ext: sandbox.Ext, state };
}

// The video is in picture-in-picture (not fullscreen): exiting must call the browser API.
{
	const { ext, state } = createExtension("video", null);
	ext.exitPictureInPicture("video");
	if (state.exitPictureInPictureCalls !== 1) {
		console.error("FAIL: exitPictureInPicture was not called while the video is in picture-in-picture");
		process.exit(1);
	}
}

// Another element is in picture-in-picture: exiting for this video must not touch it.
{
	const { ext, state } = createExtension("other", null);
	ext.exitPictureInPicture("video");
	if (state.exitPictureInPictureCalls !== 0) {
		console.error("FAIL: exitPictureInPicture was called although another element is in picture-in-picture");
		process.exit(1);
	}
}

console.log("PASS: exitPictureInPicture exits picture-in-picture for the video");
