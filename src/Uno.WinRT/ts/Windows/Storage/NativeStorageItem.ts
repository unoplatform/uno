namespace Uno.Storage {
	export class NativeStorageItem {

		private static _guidToItemMap: Map<string, FileSystemHandle | WebkitFileSystemEntry | File> = new Map<string, FileSystemHandle | WebkitFileSystemEntry | File>();
		private static _itemToGuidMap: Map<FileSystemHandle | WebkitFileSystemEntry | File, string> = new Map<FileSystemHandle | WebkitFileSystemEntry | File, string>();

		public static addItem(guid: string, item: FileSystemHandle | WebkitFileSystemEntry | File) {
			NativeStorageItem._guidToItemMap.set(guid, item);
			NativeStorageItem._itemToGuidMap.set(item, guid);
		}

		public static removeItem(guid: string) {
			const handle = NativeStorageItem._guidToItemMap.get(guid);
			NativeStorageItem._guidToItemMap.delete(guid);
			NativeStorageItem._itemToGuidMap.delete(handle);
		}

		public static getItem(guid: string): FileSystemHandle | WebkitFileSystemEntry | File {
			return NativeStorageItem._guidToItemMap.get(guid);
		}

		public static async getFile(guid: string): Promise<File> {
			const item = NativeStorageItem.getItem(guid);

			if (item instanceof File) {
				return item as File;
			}
			if (item && (item as WebkitFileSystemEntry).isFile === true) {
				const entry = item as WebkitFileSystemFileEntry;
				return await new Promise<File>((resolve, reject) => entry.file(resolve, error =>
					reject(new Error(`The file '${entry.name}' of a dropped folder could not be opened (${error && error.name}: ${error && error.message}).`))));
			}
			if (item instanceof FileSystemFileHandle) {
				return await (item as FileSystemFileHandle).getFile();
			}
			if (item instanceof FileSystemDirectoryHandle) {
				throw new Error("Item " + guid + " is a directory handle. You cannot use it as a File!");
			}

			throw new Error("Item " + guid + " is of an unknown type. You cannot use it as a File!");
		}

		public static getGuid(item: FileSystemHandle | WebkitFileSystemEntry | File): string {
			return NativeStorageItem._itemToGuidMap.get(item);
		}

		public static getInfos(...items: Array<FileSystemHandle | WebkitFileSystemEntry | File>): NativeStorageItemInfo[] {
			const itemsWithoutGuids: Array<FileSystemHandle | WebkitFileSystemEntry | File> = [];

			for (const item of items) {
				const guid = NativeStorageItem.getGuid(item);
				if (!guid) {
					itemsWithoutGuids.push(item);
				}
			}

			NativeStorageItem.storeItems(itemsWithoutGuids);

			const results: NativeStorageItemInfo[] = [];

			for (const item of items) {
				const guid = NativeStorageItem.getGuid(item);
				const info = new NativeStorageItemInfo();
				info.id = guid;
				info.name = item.name;
				info.isFile = item instanceof File || (item as FileSystemHandle).kind === "file" || (item as WebkitFileSystemEntry).isFile === true;
				if ((item as WebkitFileSystemEntry).isDirectory !== undefined) {
					info.isReadOnly = true;
				}
				results.push(info);
			}

			return results;
		}

		private static storeItems(handles: Array<FileSystemHandle | WebkitFileSystemEntry | File>) {
			const missingGuids = NativeStorageItem.generateGuids(handles.length);
			for (let i = 0; i < handles.length; i++) {
				NativeStorageItem.addItem(missingGuids[i], handles[i]);
			}
		}

		private static generateGuids(count: number): string[] {
			return Array.from({ length: count}, () => NativeStorageItem.newGuid());
		}

		private static newGuid(): string {
			const bytes = crypto.getRandomValues(new Uint8Array(16));
			bytes[6] = (bytes[6] & 0x0f) | 0x40;
			bytes[8] = (bytes[8] & 0x3f) | 0x80;

			return [...bytes]
				.map((b, i) =>
					([4, 6, 8, 10].includes(i) ? "-" : "") + b.toString(16).padStart(2, "0")
				)
				.join("");
		}
	}
}
