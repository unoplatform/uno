// Type declarations for Clipboard API
// https://developer.mozilla.org/en-US/docs/Web/API/Clipboard_API
interface ClipboardItem {
	readonly types: ReadonlyArray<string>;
	getType(type: string): Promise<Blob>;
}

interface ClipboardItemConstructor {
	new(items: Record<string, Blob | string | Promise<Blob | string>>): ClipboardItem;
	// https://developer.mozilla.org/en-US/docs/Web/API/ClipboardItem/supports_static
	supports?(type: string): boolean;
}

declare var ClipboardItem: ClipboardItemConstructor;

interface Clipboard {
	writeText(newClipText: string): Promise<void>;
	readText(): Promise<string>;
	read?(): Promise<ClipboardItem[]>;
	write?(items: ClipboardItem[]): Promise<void>;
}

interface NavigatorClipboard {
	// Only available in a secure context.
	readonly clipboard?: Clipboard;
}

interface Navigator extends NavigatorClipboard { }

namespace Uno.Utils {

	interface ClipboardTextEntry {
		type: string;
		value: string;
	}

	interface ClipboardWriteEntry {
		type: string;
		value: string;
	}

	interface ClipboardWriteFormat {
		type: string;
		custom: boolean;
	}

	interface DeferredEntry {
		type: string;
		resolve: (blob: Blob) => void;
		reject: (reason: any) => void;
	}

	// A write issued before its data was read: one promise per ClipboardItem key, settled by
	// resolveWriteAsync, and the outcome of the write itself.
	interface DeferredWrite {
		generation: number;
		entries: Map<string, DeferredEntry>;
		completion: Promise<void>;
	}

	// A system-clipboard write in the queue. A write the next one stopped waiting for is stalled.
	interface QueuedWrite {
		generation: number;
		write: () => Promise<void>;
		settled: Promise<void>;
		isSettled: boolean;
		isStalled: boolean;
		releaseCaller: () => void;
	}

	interface PasteSnapshot {
		time: number;
		texts: ClipboardTextEntry[];
		files: File[];
	}

	interface OwnContent {
		texts: ClipboardTextEntry[];
		imageBlob: Blob;
		// The File registered for the image, created once so every view shares one registration.
		imageFile: File;
	}

	// Mirrored by ClipboardContentStatus in ClipboardData.wasm.cs.
	enum ClipboardContentStatus {
		// The content is known and handed over whole: a recent paste, or this application's own write.
		Paste = "paste",
		Own = "own",
		// The content is not known yet and is resolved by the providers.
		Imminent = "imminent",
		Unknown = "unknown",
		// Outcomes of an async read.
		Async = "async",
		Empty = "empty",
		Denied = "denied",
		Failed = "failed",
		Unavailable = "unavailable",
	}

	// What managed code gets for a view: the content itself when it is known (a captured paste or
	// this application's own write), or the status telling it how the content is to be read.
	interface ClipboardContent {
		status: ClipboardContentStatus;
		texts: ClipboardTextEntry[];
		files: Uno.Storage.NativeStorageItemInfo[];
		// The MIME type of each of the files, from which managed code tells which one is the Bitmap.
		fileTypes: string[];
		image: Uno.Storage.NativeStorageItemInfo;
		// The native file registrations this content holds; released by the managed side.
		handles: string[];
		pasteShortcutTime: number;
	}

	export class Clipboard {
		private static dispatchContentChanged: () => (void | Promise<void>);

		// The DOM paste event is the only way browsers expose clipboard files (and the only
		// permission-free read), but it dies when the handler returns. This single-slot snapshot
		// bridges it to the asynchronous managed reads that follow a paste gesture.
		private static lastPaste: PasteSnapshot = null;
		private static lastPasteShortcutTime = -1;
		private static pasteWaiters: Array<(snapshot: PasteSnapshot) => void> = [];

		// Content written by the last managed SetContent/Clear, valid until an event indicates
		// the clipboard may have changed under us; null when the clipboard state is unknown.
		// Serving reads from this cache avoids permission-gated clipboard reads for content
		// this application wrote itself.
		private static ownContent: OwnContent = null;
		private static blurredSinceKnownContent = false;

		// Managed SetContent/Clear calls are numbered; one overtaken by a later call while
		// preparing its data must neither write nor publish, or the clipboard would end up with
		// content older than the last call's.
		private static latestWriteGeneration = 0;
		private static lastQueuedWrite: QueuedWrite = null;
		private static lastIssuedWrite: QueuedWrite = null;
		private static deferredWrite: DeferredWrite = null;

		// How long a write waits for the one before it. Browsers can hold a write without settling it
		// (a permission prompt nobody answers); the clipboard must not stop working for good then. A
		// normal write settles within milliseconds, and the write that goes ahead must still start
		// well inside the user activation it was called in (five seconds in Chromium and Firefox).
		private static stalledWriteTimeoutMs = 1000;

		// Files handed to managed code are registered as native storage items; a registration is
		// shared by every view built from the same content and counted per view, so it is only
		// removed once the managed side has released the last one.
		private static handleReferences: Map<string, number> = new Map<string, number>();

		private static readonly pasteFreshnessMs = 2000;
		private static readonly pasteRetentionMs = 30000;
		private static readonly pasteWaitTimeoutMs = 250;
		private static readonly pasteShortcutCorrelationMs = 1000;

		public static setup() {
			if (typeof document === "undefined") {
				return;
			}

			// Capture-phase so the snapshot is taken even when a control handles the paste itself.
			document.addEventListener("paste", Clipboard.onPasteCaptured, true);
			document.addEventListener("keydown", Clipboard.onKeyDownCaptured, true);

			// In-page copy/cut and returning from another window can change the clipboard content,
			// making the known content (the last managed write, or the last captured paste) no
			// longer authoritative. Focus alone is not enough — spurious focus events fire at
			// startup and around browser UI (e.g. permission bubbles), so invalidation requires an
			// actual blur since the content became known.
			// Capture-phase too, so a control handling the event itself cannot hide the change.
			document.addEventListener("copy", Clipboard.invalidateKnownContent, true);
			document.addEventListener("cut", Clipboard.invalidateKnownContent, true);
			window.addEventListener("blur", () => { Clipboard.blurredSinceKnownContent = true; });
			window.addEventListener("focus", () => {
				if (Clipboard.blurredSinceKnownContent) {
					Clipboard.invalidateKnownContent();
				}
			});
		}

		// Set while the copy-command fallback runs: the copy event it dispatches is this
		// write's own doing, not a change to react to.
		private static copyingWithCommand = false;

		private static invalidateKnownContent() {
			if (Clipboard.copyingWithCommand) {
				return;
			}
			Clipboard.ownContent = null;
			Clipboard.lastPaste = null;
		}

		private static onKeyDownCaptured(event: KeyboardEvent) {
			const isPasteShortcut =
				((event.ctrlKey || event.metaKey) && (event.key === "v" || event.key === "V")) ||
				(event.shiftKey && event.key === "Insert");
			if (isPasteShortcut) {
				Clipboard.lastPasteShortcutTime = performance.now();
			}
		}

		private static onPasteCaptured(event: ClipboardEvent) {
			try {
				const snapshot = Clipboard.capturePaste(event);
				if (!snapshot) {
					if (event.clipboardData) {
						Clipboard.onEmptyPaste();
					}
					return;
				}

				// The paste is what the clipboard holds now; an earlier own write is no longer
				// what a read should return once the snapshot is no longer fresh.
				Clipboard.ownContent = null;
				Clipboard.blurredSinceKnownContent = false;
				Clipboard.recordPaste(snapshot);
			} catch (e) {
				console.error(`Clipboard: failed to capture paste event: ${e}`);
			}
		}

		// A paste, even one that showed nothing, answers the paste shortcut that announced it: the
		// shortcut is no longer pending, and the views built for it resolve against the paste.
		private static recordPaste(snapshot: PasteSnapshot) {
			Clipboard.lastPaste = snapshot;
			Clipboard.lastPasteShortcutTime = -1;

			if (Clipboard.pasteWaiters.length > 0) {
				const waiters = Clipboard.pasteWaiters.splice(0, Clipboard.pasteWaiters.length);
				for (const waiter of waiters) {
					waiter(snapshot);
				}
			}

			// The snapshot is only advertised while fresh, but is retained longer so a view
			// built for a paste shortcut can still resolve against it; the files themselves
			// live on with the views that registered them.
			setTimeout(() => {
				if (Clipboard.lastPaste === snapshot) {
					Clipboard.lastPaste = null;
				}
			}, Clipboard.pasteRetentionMs);
		}

		private static isEmptyPaste(snapshot: PasteSnapshot): boolean {
			return snapshot.texts.length === 0 && snapshot.files.length === 0;
		}

		private static capturePaste(event: ClipboardEvent): PasteSnapshot {
			if (!event.clipboardData) {
				return null;
			}

			const texts: ClipboardTextEntry[] = [];
			const files: File[] = [];

			// clipboardData.files is a projection of the file-kind items, so items alone yields
			// each file exactly once. Enumerating both and deduplicating by identity is unreliable:
			// Chromium mints a fresh File instance per access for pasted image data.
			const items = event.clipboardData.items;
			if (items) {
				for (const item of items) {
					if (item.kind === "file") {
						const file = item.getAsFile();
						if (file) {
							files.push(file);
						}
					} else if (item.kind === "string") {
						const type = item.type || "text/plain";
						// getData is synchronous within a paste event (unlike item.getAsString),
						// so the payload survives past the event handler.
						// An empty payload is treated as absent: on the web an empty text write
						// is the representation of a cleared clipboard.
						const value = event.clipboardData.getData(type) || "";
						if (value) {
							texts.push({ type: Clipboard.toManagedType(type), value: value });
						}
					}
				}
			}

			// No usable entry means none of the standard formats, but not an empty clipboard:
			// representations the DataTransfer cannot carry, such as web custom formats, are
			// invisible here (see onEmptyPaste).
			if (texts.length === 0 && files.length === 0) {
				return null;
			}

			return { time: performance.now(), texts: texts, files: files };
		}

		// Browsers show a paste the standard formats (text, HTML, an image) whenever the clipboard
		// holds them, so one that shows nothing proves the clipboard holds none of them: not what
		// an earlier paste showed, nor own content made of them. The paste is recorded, empty, and
		// answers reads of those formats while fresh, like any paste. Own content made only of web
		// custom formats, which a paste never shows, may still be there and stays known.
		private static onEmptyPaste() {
			const own = Clipboard.ownContent;
			if (own && (own.imageBlob || own.texts.some(t => (t.type === "text/plain" || t.type === "text/html") && !!t.value))) {
				Clipboard.ownContent = null;
			}

			Clipboard.recordPaste({ time: performance.now(), texts: [], files: [] });
		}

		private static getFreshPasteSnapshot(): PasteSnapshot {
			const snapshot = Clipboard.lastPaste;
			if (snapshot && (performance.now() - snapshot.time) <= Clipboard.pasteFreshnessMs) {
				return snapshot;
			}
			return null;
		}

		private static emptyContent(status: ClipboardContentStatus): ClipboardContent {
			return { status: status, texts: [], files: [], fileTypes: [], image: null, handles: [], pasteShortcutTime: -1 };
		}

		// Web custom formats surface with a "web " prefix; managed code uses the bare id.
		private static toManagedType(type: string): string {
			return type.startsWith("web ") ? type.substring(4) : type;
		}

		private static isPasteImminent(): boolean {
			return Clipboard.lastPasteShortcutTime >= 0 &&
				(performance.now() - Clipboard.lastPasteShortcutTime) <= Clipboard.pasteShortcutCorrelationMs;
		}

		// Synchronous probe used by the managed GetContent(). Known content is handed over
		// whole, so the view holds what it advertised whatever happens to the clipboard next.
		public static getSnapshot(): string {
			const snapshot = Clipboard.getFreshPasteSnapshot();
			// A paste shortcut pressed since the snapshot was taken announces new content on its
			// way; a view built for it must not be bound to the previous paste.
			const shortcutPending = Clipboard.isPasteImminent() &&
				(!snapshot || snapshot.time <= Clipboard.lastPasteShortcutTime);
			let content: ClipboardContent;
			if (shortcutPending) {
				content = Clipboard.emptyContent(ClipboardContentStatus.Imminent);
				content.pasteShortcutTime = Clipboard.lastPasteShortcutTime;
			} else if (snapshot) {
				content = Clipboard.buildContentForPaste(snapshot);
			} else if (Clipboard.ownContent) {
				content = Clipboard.buildContentFromOwn(Clipboard.ownContent);
			} else {
				content = Clipboard.emptyContent(
					(navigator as NavigatorClipboard).clipboard ? ClipboardContentStatus.Unknown : ClipboardContentStatus.Unavailable);
			}
			return JSON.stringify(content);
		}

		// Resolves a view whose content was not known when it was built: for a paste shortcut
		// (pasteShortcutTime >= 0) the paste captured at or after it, which may still be on its
		// way; otherwise whatever the clipboard holds now.
		public static async getContentAsync(pasteShortcutTime: number): Promise<string> {
			if (pasteShortcutTime >= 0) {
				let snapshot = Clipboard.lastPaste;
				if (snapshot && snapshot.time < pasteShortcutTime) {
					// The retained paste predates the shortcut; new content is incoming.
					snapshot = null;
				}

				if (!snapshot && Clipboard.isPasteImminent()) {
					// The paste shortcut can reach managed code before the DOM paste event fires;
					// wait briefly for the event instead of falling back to a permission-gated read.
					snapshot = await Clipboard.waitForPasteAsync();
				}

				if (snapshot) {
					return JSON.stringify(Clipboard.buildContentForPaste(snapshot));
				}
			}

			// No paste answered the shortcut in time, or the view was not built for one. Own content is
			// only kept while nothing showed the clipboard changed (see invalidateKnownContent), so it is
			// still what the clipboard holds, and only unknown content needs the permission-gated read.
			const content = Clipboard.ownContent
				? Clipboard.buildContentFromOwn(Clipboard.ownContent)
				: await Clipboard.readAsyncClipboard();

			return JSON.stringify(content);
		}

		// Resolves with the paste the shortcut announced, empty if it showed nothing, or null when none
		// arrived in time.
		private static waitForPasteAsync(): Promise<PasteSnapshot> {
			return new Promise<PasteSnapshot>(resolve => {
				const waiter = (snapshot: PasteSnapshot) => resolve(snapshot);
				Clipboard.pasteWaiters.push(waiter);
				setTimeout(() => {
					const index = Clipboard.pasteWaiters.indexOf(waiter);
					if (index >= 0) {
						Clipboard.pasteWaiters.splice(index, 1);
						resolve(null);
					}
				}, Clipboard.pasteWaitTimeoutMs);
			});
		}

		// What a paste answers, without a permission-gated read: its content, or for a paste that showed
		// nothing, own content still known (made only of formats a paste never shows, see onEmptyPaste),
		// else nothing.
		private static buildContentForPaste(snapshot: PasteSnapshot): ClipboardContent {
			if (Clipboard.isEmptyPaste(snapshot) && Clipboard.ownContent) {
				return Clipboard.buildContentFromOwn(Clipboard.ownContent);
			}
			return Clipboard.buildContentFromPaste(snapshot);
		}

		private static buildContentFromPaste(snapshot: PasteSnapshot): ClipboardContent {
			// Registering the files as native storage items lets managed code stream them
			// on demand instead of copying their content eagerly. Managed code tells from their
			// types whether the paste is also the Bitmap (see RasterImageTypes).
			const content = Clipboard.emptyContent(ClipboardContentStatus.Paste);
			content.texts = snapshot.texts;
			content.files = Clipboard.retainHandles(snapshot.files, content);
			content.fileTypes = snapshot.files.map(file => file.type);

			return content;
		}

		private static buildContentFromOwn(own: OwnContent): ClipboardContent {
			const content = Clipboard.emptyContent(ClipboardContentStatus.Own);
			content.texts = own.texts;

			if (own.imageBlob) {
				if (!own.imageFile) {
					const fileName = "clipboard" + Clipboard.getImageExtension(own.imageBlob.type);
					own.imageFile = new File([own.imageBlob], fileName, { type: own.imageBlob.type });
				}
				content.image = Clipboard.retainHandles([own.imageFile], content)[0];
			}

			return content;
		}

		// Registers the files (a File already registered keeps its id) and counts a reference
		// to each on behalf of the content, which the managed side releases when it is done.
		private static retainHandles(files: File[], content: ClipboardContent): Uno.Storage.NativeStorageItemInfo[] {
			if (files.length === 0) {
				return [];
			}

			const infos = Uno.Storage.NativeStorageItem.getInfos(...files);
			for (const info of infos) {
				if (content.handles.indexOf(info.id) < 0) {
					content.handles.push(info.id);
					Clipboard.handleReferences.set(info.id, (Clipboard.handleReferences.get(info.id) || 0) + 1);
				}
			}

			return infos;
		}

		public static releaseHandles(ids: string) {
			for (const id of ids.split(";")) {
				const references = Clipboard.handleReferences.get(id);
				if (!references) {
					continue;
				}

				if (references > 1) {
					Clipboard.handleReferences.set(id, references - 1);
				} else {
					Clipboard.handleReferences.delete(id);
					Uno.Storage.NativeStorageItem.removeItem(id);
				}
			}
		}

		private static async readAsyncClipboard(): Promise<ClipboardContent> {
			const nav = navigator as NavigatorClipboard;
			if (!nav.clipboard) {
				return Clipboard.emptyContent(ClipboardContentStatus.Unavailable);
			}

			if (nav.clipboard.read) {
				let items: ClipboardItem[];
				try {
					items = await nav.clipboard.read();
				} catch (e) {
					return Clipboard.failedRead(e);
				}

				const content = Clipboard.emptyContent(ClipboardContentStatus.Async);
				for (const item of items) {
					for (const type of item.types) {
						// A representation that cannot be loaded is left out rather than failing
						// the formats that can.
						try {
							if (type === "image/png") {
								if (!content.image) {
									const blob = await item.getType(type);
									const file = new File([blob], "clipboard" + Clipboard.getImageExtension(type), { type: type });
									content.image = Clipboard.retainHandles([file], content)[0];
								}
							} else if (type.startsWith("image/")) {
								// The Bitmap format is a raster image, and PNG is the only raster type browsers
								// deliver here; other image types, such as SVG in Chromium, are not a Bitmap.
								continue;
							} else {
								const blob = await item.getType(type);
								const value = await blob.text();
								// An empty payload is treated as absent: on the web an empty text
								// write is the representation of a cleared clipboard.
								if (value) {
									content.texts.push({ type: Clipboard.toManagedType(type), value: value });
								}
							}
						} catch (e) {
							console.warn(`Clipboard: the '${type}' representation could not be read and was skipped: ${e}`);
						}
					}
				}

				if (content.texts.length === 0 && !content.image) {
					content.status = ClipboardContentStatus.Empty;
				}
				return content;
			}

			// Older engines without read(): plain text is the best we can do.
			try {
				const text = await nav.clipboard.readText();
				const content = Clipboard.emptyContent(text ? ClipboardContentStatus.Async : ClipboardContentStatus.Empty);
				if (text) {
					content.texts.push({ type: "text/plain", value: text });
				}
				return content;
			} catch (e) {
				return Clipboard.failedRead(e);
			}
		}

		// A read the browser refuses (no permission or user activation, page not focused, blocked by the
		// permissions policy) is an expected outcome, reported as a denial and logged at debug level; any
		// other failure is one the application cannot do anything about, logged as an error.
		private static failedRead(error: unknown): ClipboardContent {
			const denied = error instanceof DOMException && error.name === "NotAllowedError";
			if (denied) {
				console.debug(`Clipboard: failed to read from clipboard: ${error}`);
			} else {
				console.error(`Clipboard: failed to read from clipboard: ${error}`);
			}
			return Clipboard.emptyContent(denied ? ClipboardContentStatus.Denied : ClipboardContentStatus.Failed);
		}

		private static getImageExtension(mimeType: string): string {
			switch (mimeType) {
				case "image/png": return ".png";
				case "image/jpeg": return ".jpg";
				case "image/gif": return ".gif";
				case "image/bmp": return ".bmp";
				case "image/webp": return ".webp";
				default: return "";
			}
		}

		// The call is dropped when a later SetContent/Clear got here first; a write the earlier
		// call had issued is failed so it cannot land after this one.
		private static beginGeneration(generation: number): boolean {
			if (generation < Clipboard.latestWriteGeneration) {
				return false;
			}
			Clipboard.latestWriteGeneration = generation;
			Clipboard.failDeferredWrite("The write was superseded by a later one.");
			return true;
		}

		private static failDeferredWrite(reason: string) {
			const deferred = Clipboard.deferredWrite;
			if (deferred) {
				Clipboard.deferredWrite = null;
				for (const entry of deferred.entries.values()) {
					entry.reject(new Error(reason));
				}
			}
		}

		// Native writes are issued one at a time, each only if its call is still the latest
		// when its turn comes, so the browser clipboard ends in the state of the last managed
		// call even when an earlier write is still pending or a ContentChanged handler issued
		// a newer call while this one was being published. A write failing after it was
		// superseded is expected and not reported.
		// A write still pending after stalledWriteTimeoutMs is stalled: the next one goes ahead and
		// the stalled write's caller is released, as for a superseded write. The browser cannot
		// cancel it, so if it lands after the latest write did, the latest write is issued again.
		private static commitWriteAsync(generation: number, write: () => Promise<void>): Promise<void> {
			const queued: QueuedWrite = { generation: generation, write: write, settled: null, isSettled: false, isStalled: false, releaseCaller: null };
			const outcome = Clipboard.waitForWrite(Clipboard.lastQueuedWrite).then(() => {
				if (generation !== Clipboard.latestWriteGeneration) {
					return false;
				}
				Clipboard.lastIssuedWrite = queued;
				return write().then(() => true);
			});
			// A rejected write (no user gesture) must not hold up the ones after it.
			queued.settled = outcome.then(landed => {
				queued.isSettled = true;
				if (landed && queued.isStalled) {
					Clipboard.reissueLatestWrite(queued);
				}
			}, () => {
				queued.isSettled = true;
			});
			Clipboard.lastQueuedWrite = queued;

			return new Promise<void>((resolve, reject) => {
				queued.releaseCaller = resolve;
				outcome.then(() => resolve(), e => {
					if (generation === Clipboard.latestWriteGeneration) {
						reject(e);
					} else {
						resolve();
					}
				});
			});
		}

		// No timer runs unless a write is still pending when the next one comes.
		private static waitForWrite(previous: QueuedWrite): Promise<void> {
			if (!previous || previous.isSettled) {
				return Promise.resolve();
			}

			return new Promise<void>(resolve => {
				const timer = setTimeout(() => {
					previous.isStalled = true;
					console.debug(`Clipboard: a write still pending after ${Clipboard.stalledWriteTimeoutMs} ms was overtaken by a later one.`);
					previous.releaseCaller();
					resolve();
				}, Clipboard.stalledWriteTimeoutMs);
				previous.settled.then(() => {
					clearTimeout(timer);
					resolve();
				});
			});
		}

		// A stalled write landed late. If the latest write had already landed, the stalled one
		// overwrote it: the latest write is issued again. That can be refused, which leaves the older
		// content. A latest write still pending lands on top anyway, or reports its own failure.
		private static reissueLatestWrite(stalled: QueuedWrite) {
			const latest = Clipboard.lastIssuedWrite;
			if (!latest || latest === stalled || !latest.isSettled || latest.generation !== Clipboard.latestWriteGeneration) {
				return;
			}

			console.debug("Clipboard: a stalled write completed late; the latest content is written again.");
			Clipboard.commitWriteAsync(latest.generation, latest.write).catch(e => {
				console.warn(`Clipboard: the latest content could not be written again after a stalled write completed late: ${e}`);
			});
		}

		private static publishOwnContent(ownContent: OwnContent) {
			Clipboard.ownContent = ownContent;
			// The write replaces whatever a paste captured before it.
			Clipboard.lastPaste = null;
			Clipboard.lastPasteShortcutTime = -1;
			// A write issued while the window is already blurred must still invalidate on refocus.
			Clipboard.blurredSinceKnownContent = !document.hasFocus();
			Clipboard.onClipboardChanged();
		}

		// Issues the system-clipboard write of a managed SetContent before its data is read.
		// Browsers only accept the write inside the user activation the call was made in, and a
		// ClipboardItem takes a promise per format to be filled in afterwards; the formats
		// themselves are known up front.
		public static beginWrite(generation: number, formatsJson: string): void {
			if (!Clipboard.beginGeneration(generation)) {
				return;
			}

			const nav = navigator as NavigatorClipboard;
			if (!(nav.clipboard && nav.clipboard.write && typeof ClipboardItem !== "undefined")) {
				// The fallbacks can only carry plain text, written once it is known.
				return;
			}

			const formats: ClipboardWriteFormat[] = JSON.parse(formatsJson);
			const record: Record<string, Promise<Blob>> = {};
			const entries = new Map<string, DeferredEntry>();
			for (const format of formats) {
				const key = format.custom ? "web " + format.type : format.type;
				if (format.custom && !Clipboard.supportsCustomFormat(key)) {
					console.warn(`Clipboard: custom format '${format.type}' is not supported by this browser and was skipped.`);
					continue;
				}
				const representation = new Promise<Blob>((resolve, reject) => entries.set(key, { type: format.type, resolve: resolve, reject: reject }));
				// A write dropped before the browser took it leaves no one to observe the rejection.
				representation.catch(() => { });
				record[key] = representation;
			}

			const deferred: DeferredWrite = { generation: generation, entries: entries, completion: null };
			if (entries.size > 0) {
				// A single ClipboardItem so all formats are written atomically, as WinUI does.
				const item = new ClipboardItem(record);
				deferred.completion = Clipboard.commitWriteAsync(generation, () => nav.clipboard.write([item]));
			} else {
				// Nothing the browser can carry, but SetContent replaces the clipboard: the
				// previous content must not stay visible to other applications.
				deferred.completion = Clipboard.commitWriteAsync(generation, () => nav.clipboard.writeText(""));
			}

			// resolveWriteAsync reports the outcome; a write failed by abortWrite has no one left to
			// observe it.
			deferred.completion.catch(() => { });
			Clipboard.deferredWrite = deferred;
		}

		// Hands over the data of the write beginWrite issued (or, without ClipboardItem support,
		// writes the plain text now) and reports how the write went.
		public static async resolveWriteAsync(generation: number, entriesJson: string, imageBytes: any, imageMimeType: string): Promise<void> {
			if (generation !== Clipboard.latestWriteGeneration) {
				return;
			}

			const entries: ClipboardWriteEntry[] = JSON.parse(entriesJson);
			let imageBlob: Blob = null;
			if (!!imageMimeType && !!imageBytes) {
				const bytes = imageBytes instanceof Uint8Array ? imageBytes : new Uint8Array(imageBytes);
				imageBlob = new Blob([bytes], { type: imageMimeType });
			}

			// Cache optimistically (with every entry, even formats the browser rejects) so a
			// GetContent immediately following SetContent sees the new state, and in-process
			// reads round-trip with full fidelity as they would on WinUI. The system-clipboard
			// write is best-effort: browsers reject it outside a user gesture. The cache keeps
			// the content readable in-process either way (matching WinUI semantics); only
			// sharing with other applications is lost. A rejection propagates so the managed
			// side can log it.
			const ownContent: OwnContent = {
				imageBlob: imageBlob,
				imageFile: null,
				texts: entries.map(e => ({ type: e.type, value: e.value })),
			};
			Clipboard.publishOwnContent(ownContent);

			// A ContentChanged handler may have issued a newer call, dropping this write.
			if (generation !== Clipboard.latestWriteGeneration) {
				return;
			}

			const deferred = Clipboard.deferredWrite;
			if (deferred && deferred.generation === generation) {
				if (imageBlob && imageBlob.type !== "image/png") {
					// Browsers only accept image/png for clipboard writes.
					const png = await Clipboard.tryTranscodeToPng(imageBlob);
					if (png) {
						imageBlob = png;
						ownContent.imageBlob = png;
					}

					// Superseded while transcoding: the entries have been failed already.
					if (Clipboard.deferredWrite !== deferred) {
						return;
					}
				}

				Clipboard.deferredWrite = null;
				for (const [key, entry] of deferred.entries) {
					if (key === "image/png") {
						if (imageBlob && imageBlob.type === "image/png") {
							entry.resolve(imageBlob);
						} else {
							// This fails the write as a whole; the cache still serves the image in-process.
							entry.reject(new Error("The image could not be transcoded to PNG."));
						}
					} else {
						const value = entries.find(e => e.type === entry.type);
						if (!value) {
							console.warn(`Clipboard: no data was available for format '${entry.type}'; it was written empty.`);
						}
						// The key carries the "web " prefix of a custom format; the blob's type is the MIME type.
						entry.resolve(new Blob([value ? value.value : ""], { type: entry.type }));
					}
				}

				await deferred.completion;
				return;
			}

			// Fallbacks can only carry plain text.
			const text = entries.find(e => e.type === "text/plain");
			const nav = navigator as NavigatorClipboard;
			if (nav.clipboard) {
				await Clipboard.commitWriteAsync(generation, () => nav.clipboard.writeText(text ? text.value : ""));
				return;
			}

			await Clipboard.commitWriteAsync(generation, async () => Clipboard.writeTextWithCommand(text ? text.value : ""));
		}

		// Without the async clipboard API, the copy command writes what its copy event hands it, empty text
		// included, with no selection needed. Browsers only run it during a user gesture.
		private static writeTextWithCommand(text: string) {
			const onCopy = (event: ClipboardEvent) => {
				if (event.clipboardData) {
					event.clipboardData.setData("text/plain", text);
					event.preventDefault();
				}
			};
			document.addEventListener("copy", onCopy, true);
			Clipboard.copyingWithCommand = true;
			try {
				if (!document.execCommand("copy")) {
					throw new Error("The browser rejected the copy command.");
				}
			} finally {
				Clipboard.copyingWithCommand = false;
				document.removeEventListener("copy", onCopy, true);
			}
		}

		// The data of the write beginWrite issued could not be prepared.
		public static abortWrite(generation: number) {
			if (Clipboard.deferredWrite && Clipboard.deferredWrite.generation === generation) {
				Clipboard.failDeferredWrite("The data to write could not be prepared.");
			}
		}

		// Guarded so an engine rejecting an unparsable format id cannot abort the whole write.
		private static supportsCustomFormat(webType: string): boolean {
			try {
				return !!(ClipboardItem.supports && ClipboardItem.supports(webType));
			} catch (e) {
				return false;
			}
		}

		private static async tryTranscodeToPng(blob: Blob): Promise<Blob> {
			try {
				const source = await Clipboard.decodeImageAsync(blob);
				try {
					const width = source instanceof HTMLImageElement ? source.naturalWidth : source.width;
					const height = source instanceof HTMLImageElement ? source.naturalHeight : source.height;

					// OffscreenCanvas is preferred; an ordinary canvas serves engines without it.
					if (typeof (globalThis as any).OffscreenCanvas !== "undefined") {
						const canvas = new (globalThis as any).OffscreenCanvas(width, height);
						const context = canvas.getContext("2d");
						if (!context) {
							return null;
						}
						context.drawImage(source, 0, 0);
						return await canvas.convertToBlob({ type: "image/png" });
					}

					const canvas = document.createElement("canvas");
					canvas.width = width;
					canvas.height = height;
					const context = canvas.getContext("2d");
					if (!context) {
						return null;
					}
					context.drawImage(source, 0, 0);
					return await new Promise<Blob>(resolve => canvas.toBlob(resolve, "image/png"));
				} finally {
					if (!(source instanceof HTMLImageElement)) {
						source.close();
					}
				}
			} catch (e) {
				console.warn(`Clipboard: failed to transcode image to PNG: ${e}`);
				return null;
			}
		}

		private static async decodeImageAsync(blob: Blob): Promise<ImageBitmap | HTMLImageElement> {
			if (typeof createImageBitmap !== "undefined") {
				return await createImageBitmap(blob);
			}

			// Engines without createImageBitmap decode through an image element instead.
			const url = URL.createObjectURL(blob);
			try {
				const image = new Image();
				await new Promise<void>((resolve, reject) => {
					image.onload = () => resolve();
					image.onerror = () => reject(new Error("The image could not be decoded."));
					image.src = url;
				});
				return image;
			} finally {
				URL.revokeObjectURL(url);
			}
		}

		public static async clearAsync(generation: number): Promise<void> {
			if (!Clipboard.beginGeneration(generation)) {
				return;
			}

			Clipboard.publishOwnContent({ texts: [], imageBlob: null, imageFile: null });

			// Browsers cannot truly empty the clipboard; an empty text write is the closest
			// equivalent. The cleared state is kept for in-process reads even when the
			// browser rejects the write (no user gesture).
			const nav = navigator as NavigatorClipboard;
			if (nav.clipboard) {
				await Clipboard.commitWriteAsync(generation, () => nav.clipboard.writeText(""));
			} else {
				await Clipboard.commitWriteAsync(generation, async () => Clipboard.writeTextWithCommand(""));
			}
		}

		public static startContentChanged() {
			// Capture-phase like the paste snapshot, so a control that stops the event from
			// bubbling cannot leave subscribers unaware of content the snapshot already holds.
			// Registered after the snapshot listener, so the snapshot is in place when raised.
			['cut', 'copy', 'paste'].forEach(function (event) {
				document.addEventListener(event, Clipboard.onClipboardChanged, true);
			});

			// Browsers cannot observe external clipboard changes; re-raising on focus lets
			// subscribers re-query after the user may have copied content in another window.
			window.addEventListener("focus", Clipboard.onClipboardChanged);
		}

		public static stopContentChanged() {
			['cut', 'copy', 'paste'].forEach(function (event) {
				document.removeEventListener(event, Clipboard.onClipboardChanged, true);
			});

			window.removeEventListener("focus", Clipboard.onClipboardChanged);
		}

		private static onClipboardChanged() {
			if (Clipboard.copyingWithCommand) {
				return;
			}
			if (!Clipboard.dispatchContentChanged) {
				if ((<any>globalThis).Uno.UI.Runtime.WebAssemblyThreading.isThreadingEnabled()) {
					Clipboard.dispatchContentChanged = (<any>globalThis).DotnetExports.Uno.Windows.ApplicationModel.DataTransfer.Clipboard.DispatchContentChangedAsync;
				} else {
					Clipboard.dispatchContentChanged = (<any>globalThis).DotnetExports.Uno.Windows.ApplicationModel.DataTransfer.Clipboard.DispatchContentChanged;
				}
			}
			Clipboard.dispatchContentChanged();
		}
	}

	Clipboard.setup();
}
