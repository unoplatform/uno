// Regression test for #27698: blitSoftware must not throw when a heap growth
// detached the pixel view. Runs the real ts/Runtime/SoftwareBrowserRenderer.ts
// (transpiled) against a mocked ImageData and Emscripten Module.
// Usage: TYPESCRIPT_JS=<path to typescript.js> node SoftwareBrowserRenderer.test.cjs
"use strict";

const fs = require("fs");
const path = require("path");
const assert = require("assert");
const vm = require("vm");

const ts = require(process.env.TYPESCRIPT_JS || "typescript");

const srcPath = path.join(__dirname, "..", "ts", "Runtime", "SoftwareBrowserRenderer.ts");
const source = fs.readFileSync(srcPath, "utf8");
const js = ts.transpileModule(source, {
	compilerOptions: { target: ts.ScriptTarget.ES2017, module: ts.ModuleKind.None },
}).outputText;

let putCalls = 0;

class ImageData {
	constructor(data, width, height) {
		// Mirrors the browser check that surfaces as the reported InvalidStateError.
		if (data.length === 0) {
			throw new Error("Failed to construct 'ImageData': The input data has zero elements.");
		}
		if (data.length !== width * height * 4) {
			throw new Error("Failed to construct 'ImageData': The input data length is not valid.");
		}
		this.data = data;
	}
}

const Module = {
	HEAPU8: new Uint8Array(1024),
	_malloc: () => 0,
	_free: () => {},
};

const sandbox = { Module, ImageData, Uint8ClampedArray, Uint8Array, ArrayBuffer };
vm.createContext(sandbox);
vm.runInContext(js, sandbox);
const Renderer = sandbox.Uno.UI.Runtime.SoftwareBrowserRenderer;

function createInstance() {
	const ctx2D = { putImageData: () => { putCalls++; } };
	const canvas = { getContext: () => ctx2D };
	const instance = new Renderer(canvas);
	Renderer.resizePixelBuffer(instance, 4, 4);
	return instance;
}

// Case 1: the view is valid, so the frame is presented as before.
{
	putCalls = 0;
	const instance = createInstance();
	Renderer.blitSoftware(instance, 4, 4);
	assert.strictEqual(putCalls, 1, "valid pixel view should be presented once");
}

// Case 2: a heap growth between acquire and present detaches the view.
{
	putCalls = 0;
	const instance = createInstance();
	const oldHeap = Module.HEAPU8.buffer;
	structuredClone(oldHeap, { transfer: [oldHeap] }); // detaches oldHeap, as heap growth does
	Module.HEAPU8 = new Uint8Array(new ArrayBuffer(2048));
	assert.strictEqual(instance.clampedArray.length, 0, "precondition: view must be detached");

	Renderer.blitSoftware(instance, 4, 4);

	assert.strictEqual(putCalls, 1, "detached pixel view should be rebuilt and presented");
	assert.strictEqual(instance.clampedArray.length, 64);
	assert.strictEqual(instance.clampedArray.buffer, Module.HEAPU8.buffer);
}

console.log("SoftwareBrowserRenderer blit tests passed");
