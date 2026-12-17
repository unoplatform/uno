// Regression test for DisplayRequest: the screen wake lock must be requested again
// when the page becomes visible while a display request is still active, and every
// replaced or deactivated sentinel must be released.
// Usage: node DisplayRequest.visibility.test.mjs <path to DisplayRequest.ts>
// The TypeScript source is transpiled in-process, so the test always exercises the
// code in the working tree rather than a prebuilt artifact.
import { readFileSync } from "node:fs";
import module from "node:module";
import vm from "node:vm";

const sourcePath = process.argv[2];
if (!sourcePath) {
	console.error("Usage: node DisplayRequest.visibility.test.mjs <DisplayRequest.ts>");
	process.exit(2);
}

let requestCount = 0;
const liveSentinels = new Set();
const listeners = [];
const fakeDocument = {
	visibilityState: "visible",
	addEventListener(type, fn) {
		if (type === "visibilitychange" && !listeners.includes(fn)) {
			listeners.push(fn);
		}
	},
};
const fakeNavigator = {
	wakeLock: {
		request() {
			requestCount++;
			const sentinel = {
				released: false,
				release() {
					sentinel.released = true;
					liveSentinels.delete(sentinel);
					return Promise.resolve();
				},
			};
			liveSentinels.add(sentinel);
			return Promise.resolve(sentinel);
		},
	},
};
Object.defineProperty(globalThis, "document", { value: fakeDocument, configurable: true, writable: true });
Object.defineProperty(globalThis, "navigator", { value: fakeNavigator, configurable: true, writable: true });

const source = readFileSync(sourcePath, "utf8").replace(/^\uFEFF/, "");
const compiled = module.stripTypeScriptTypes(source, { mode: "transform" });
vm.runInThisContext(compiled, { filename: sourcePath });

const { DisplayRequest } = globalThis.Windows.System.Display;

// Lets pending promise callbacks (sentinel acquisition and release) run.
const flush = () => new Promise(resolve => setTimeout(resolve, 0));

// Mirrors the browser: hiding the page releases every active wake lock.
async function visibilityChanged(state) {
	fakeDocument.visibilityState = state;
	if (state === "hidden") {
		for (const sentinel of [...liveSentinels]) {
			sentinel.release();
		}
	}
	for (const fn of listeners) {
		fn();
	}
	await flush();
}

const failures = [];
function expectCount(expected, label) {
	if (requestCount !== expected) {
		failures.push(`${label}: expected ${expected} wake lock requests, got ${requestCount}`);
	}
}
function expectLive(expected, label) {
	if (liveSentinels.size !== expected) {
		failures.push(`${label}: expected ${expected} held wake locks, got ${liveSentinels.size}`);
	}
}

DisplayRequest.activateScreenLock();
await flush();
expectCount(1, "after activate");
expectLive(1, "after activate");

await visibilityChanged("hidden");
expectCount(1, "after hidden");
expectLive(0, "after hidden");

await visibilityChanged("visible");
expectCount(2, "after becoming visible while active");
expectLive(1, "after becoming visible while active");

// A visible event while the lock is still held must release the replaced sentinel.
await visibilityChanged("visible");
expectCount(3, "after visible while lock still held");
expectLive(1, "after visible while lock still held");

DisplayRequest.deactivateScreenLock();
await flush();
expectLive(0, "after deactivate");

await visibilityChanged("visible");
expectCount(3, "after deactivate and visible");
expectLive(0, "after deactivate and visible");

if (failures.length > 0) {
	console.error(failures.join("\n"));
	process.exit(1);
}
console.log("DisplayRequest visibility test passed");
