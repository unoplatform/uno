namespace Windows.ApplicationModel.DataTransfer.DragDrop.Core {

	export class BrowserDragDropExtension {
		// https://developer.mozilla.org/en-US/docs/Web/API/HTML_Drag_and_Drop_API

		private static _dispatchDropEventMethod: any;
		private static _lastAcceptedOperation: ("copy" | "link" | "move" | "none");
		private static _nextDropId: number = 0;
		private static _pendingDropId: number;
		private static _idToContent: Map<number, Array<Promise<FileSystemHandle | WebkitFileSystemEntry | File | string | null>>> = new Map<number, Array<Promise<FileSystemHandle | WebkitFileSystemEntry | File | string | null>>>();

		public static async init() {
			const exports = await (<any>globalThis).Module.getAssemblyExports("Uno.UI.Runtime.WebAssembly.Browser");

			if ((<any>globalThis).Uno.UI.Runtime.WebAssemblyThreading.isThreadingEnabled()) {
				BrowserDragDropExtension._dispatchDropEventMethod = exports.Uno.UI.Runtime.BrowserDragDropExtension.OnNativeDropEventAsync;
			} else {
				BrowserDragDropExtension._dispatchDropEventMethod = exports.Uno.UI.Runtime.BrowserDragDropExtension.OnNativeDropEvent;
			}

			// Events fired on the drop target
			// Note: dragenter and dragover events will enable drop on the app
			document.addEventListener("dragenter", BrowserDragDropExtension.onDragDropEvent);
			document.addEventListener("dragover", BrowserDragDropExtension.onDragDropEvent);
			document.addEventListener("dragleave", BrowserDragDropExtension.onDragDropEvent); // Seems to be raised also on drop?
			document.addEventListener("drop", BrowserDragDropExtension.onDragDropEvent);

			// #18854: Prevent the browser default selection drag preview.
			document.addEventListener('dragstart', e => e.preventDefault());
		}

		private static onDragDropEvent(evt: DragEvent): any {
			if (evt.type == "dragleave"
				&& evt.clientX > 0
				&& evt.clientX < document.documentElement.clientWidth
				&& evt.clientY > 0
				&& evt.clientY < document.documentElement.clientHeight) {
				// We ignore all dragleave events if the pointer is still over the window.
				// This is to mute bubbling of drag leave when crossing boundaries of any elements on the app.
				return;
			}

			// The items are listed at enter and again at drop: some browsers (Safari) list only some of them, or none, before the drop.
			let dataItems = "";
			let allowedOperations = "";
			let hasFiles = false;
			if (evt.type == "dragenter") {
				if (BrowserDragDropExtension._pendingDropId > 0) {
					// For the same reason as above, we ignore all dragenter if there is already a pending active drop
					return;
				}
				BrowserDragDropExtension._pendingDropId = ++BrowserDragDropExtension._nextDropId;

				dataItems = BrowserDragDropExtension.listItems(evt.dataTransfer, false);
				hasFiles = Array.prototype.indexOf.call(evt.dataTransfer.types, "Files") >= 0;
				allowedOperations = evt.dataTransfer.effectAllowed;
			} else if (evt.type == "drop") {
				dataItems = BrowserDragDropExtension.listItems(evt.dataTransfer, true);

				// Make sure to get **ALL** items content **before** returning from drop
				// (data.items and each instance of item will be cleared)
				BrowserDragDropExtension._idToContent.set(BrowserDragDropExtension._pendingDropId, BrowserDragDropExtension.beginRetrieveItems(evt.dataTransfer));
			}

			try {
				const acceptedOperation = BrowserDragDropExtension._dispatchDropEventMethod(
					evt.type,
					allowedOperations,
					evt.dataTransfer.dropEffect,
					dataItems,
					hasFiles,
					evt.timeStamp,
					evt.clientX,
					evt.clientY,
					BrowserDragDropExtension._pendingDropId,
					evt.buttons,
					evt.shiftKey,
					evt.ctrlKey,
					evt.altKey);

				if ((<any>globalThis).Uno.UI.Runtime.WebAssemblyThreading.isThreadingEnabled()) {
					evt.dataTransfer.dropEffect = BrowserDragDropExtension._lastAcceptedOperation ?? "none";

					const dropId = BrowserDragDropExtension._pendingDropId;

					(acceptedOperation as Promise<string>).then((operation: any) => {
						if (BrowserDragDropExtension._pendingDropId === dropId) {
							BrowserDragDropExtension._lastAcceptedOperation = operation;
						}
					}).catch(() => console.warn("[DragDrop] Couldn't dispatch the drop event"));
				} else {
					evt.dataTransfer.dropEffect = acceptedOperation;
				}
			} finally {
				// No matter if the managed code handled the event, we want to prevent the default behavior (like opening a drop link)
				evt.preventDefault();

				if (evt.type == "dragleave" || evt.type == "drop") {
					BrowserDragDropExtension._pendingDropId = 0;
					BrowserDragDropExtension._lastAcceptedOperation = undefined;
				}
			}
		}

		private static listItems(data: DataTransfer, withDirectories: boolean): string {
			const items = new Array<any>();
			for (let itemId = 0; itemId < data.items.length; itemId++) {
				const item = data.items[itemId];
				const entry = withDirectories && item.kind == "file" && item.webkitGetAsEntry ? item.webkitGetAsEntry() : null;
				items.push({ id: itemId, kind: item.kind, type: item.type, isDirectory: !!entry && entry.isDirectory });
			}
			return JSON.stringify(items);
		}

		private static beginRetrieveItems(data: DataTransfer): Array<Promise<FileSystemHandle | WebkitFileSystemEntry | File | string | null>> {
			const promises: Array<Promise<FileSystemHandle | WebkitFileSystemEntry | File | string | null>> = [];
			for (let i = 0; i < data.items.length; i++) {
				if (data.items[i].kind == "string") {
					promises.push(BrowserDragDropExtension.getText(data.items[i]));
				} else {
					promises.push(BrowserDragDropExtension.getAsFile(data.items[i]));
				}
			}
			return promises;
		}

		public static retrieveText(pendingDropId: number, itemId: number): Promise<string> {
			const data = BrowserDragDropExtension._idToContent.get(pendingDropId);
			if (!data) {
				throw new Error(`retrieveFiles failed to find pending drag and drop data for id ${pendingDropId}.`);
			}

			return data[itemId] as Promise<string>;
		}

		public static async retrieveFiles(pendingDropId: number, itemIds: Int32Array): Promise<string> {
			const data = BrowserDragDropExtension._idToContent.get(pendingDropId);
			if (!data) {
				throw new Error(`retrieveFiles failed to find pending drag and drop data for id ${pendingDropId}.`);
			}

			const selected = Array.from(itemIds).map(i => data[i] as Promise<FileSystemHandle | WebkitFileSystemEntry | File>);
			const fileHandles = await Promise.all(selected);

			// An item the browser gives no file for is left out, so that the other items still arrive.
			const readable = fileHandles.filter((item, index) => {
				if (!item) {
					console.warn(`[DragDrop] Dropped item #${itemIds[index]} could not be read and is left out.`);
				}
				return !!item;
			});
			const infos = Uno.Storage.NativeStorageItem.getInfos(...readable);
			return JSON.stringify(infos);
		}

		public static removeId(id: number) {
			BrowserDragDropExtension._idToContent.delete(id);
		}

		private static getAsFile(item: DataTransferItem): Promise<FileSystemHandle | WebkitFileSystemEntry | File> {
			// The entry and the file can only be taken while the drop event runs, so both are taken before awaiting the handle.
			const entry = item.webkitGetAsEntry ? item.webkitGetAsEntry() : null;
			const fallback: WebkitFileSystemEntry | File = entry && entry.isDirectory ? entry : (item.getAsFile() ?? entry);

			if (item.getAsFileSystemHandle) {
				// The handle is null for an item not backed by a file on disk (a script-made file, for example).
				return item.getAsFileSystemHandle().then(handle => handle ?? fallback, () => fallback);
			} else {
				return Promise.resolve(fallback);
			}
		}

		private static getText(item: DataTransferItem): Promise<string> {
			return new Promise((resolve, reject) => {
				const timeout = setTimeout(() => reject("Timeout: for security reason, you cannot access data before drop."), 15000);

				item.getAsString(str => {
					clearTimeout(timeout);
					resolve(str);
				});
			});
		}
	}
}

// declarations from Uno winrt
declare namespace Uno.Storage {
	class NativeStorageItem {
		private static generateGuidBinding;
		private static _guidToItemMap;
		private static _itemToGuidMap;
		static addItem(guid: string, item: FileSystemHandle | File): void;
		static removeItem(guid: string): void;
		static getItem(guid: string): FileSystemHandle | File;
		static getFile(guid: string): Promise<File>;
		static getGuid(item: FileSystemHandle | File): string;
		static getInfos(...items: Array<FileSystemHandle | WebkitFileSystemEntry | File>): NativeStorageItemInfo[];
		private static storeItems;
		private static generateGuids;
	}
}
declare namespace Uno.Storage {
	class NativeStorageItemInfo {
		id: string;
		name: string;
		path: string;
		isFile: boolean;
	}
}
