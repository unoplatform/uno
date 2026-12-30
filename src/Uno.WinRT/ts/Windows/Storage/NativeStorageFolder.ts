namespace Uno.Storage {

	export class NativeStorageFolder {

		/**
		 * Creates a new folder inside another folder.
		 * @param parentGuid The GUID of the folder to create in.
		 * @param folderName The name of the new folder.
		 */
		public static async createFolderAsync(parentGuid: string, folderName: string): Promise<string> {
			try {
				const parentHandle = <FileSystemDirectoryHandle>NativeStorageItem.getItem(parentGuid);

				const newDirectoryHandle = await parentHandle.getDirectoryHandle(folderName, {
					create: true,
				});

				const info = NativeStorageItem.getInfos(newDirectoryHandle)[0];
				return JSON.stringify(info);
			}
			catch {
				console.log("Could not create folder" + folderName);
				return null;
			}
		}

		/**
		 * Creates a new file inside another folder.
		 * @param parentGuid The GUID of the folder to create in.
		 * @param folderName The name of the new file.
		 */
		public static async createFileAsync(parentGuid: string, fileName: string): Promise<string> {
			try {
				const parentHandle = <FileSystemDirectoryHandle>NativeStorageItem.getItem(parentGuid);

				const newFileHandle = await parentHandle.getFileHandle(fileName, {
					create: true,
				});

				const info = NativeStorageItem.getInfos(newFileHandle)[0];
				return JSON.stringify(info);
			}
			catch {
				console.log("Could not create file " + fileName);
				return null;
			}
		}

		/**
		 * Tries to get a folder in the given parent folder by name.
		 * @param parentGuid The GUID of the parent folder to get.
		 * @param folderName The name of the folder to look for.
		 * @returns A GUID of the folder if found, otherwise null.
		 */
		public static async tryGetFolderAsync(parentGuid: string, folderName: string): Promise<string> {
			const parent = NativeStorageItem.getItem(parentGuid);
			if (NativeStorageFolder.isDirectoryEntry(parent)) {
				const entry = NativeStorageFolder.isPlainName(folderName)
					? await new Promise<WebkitFileSystemEntry>(resolve => parent.getDirectory(folderName, {}, resolve, () => resolve(null)))
					: null;
				return entry ? JSON.stringify(NativeStorageItem.getInfos(entry)[0]) : null;
			}

			const parentHandle = <FileSystemDirectoryHandle>parent;

			let nestedDirectoryHandle: FileSystemDirectoryHandle = undefined;

			try {
				nestedDirectoryHandle = await parentHandle.getDirectoryHandle(folderName);
			} catch (ex) {
				return null;
			}

			if (nestedDirectoryHandle) {
				return JSON.stringify(NativeStorageItem.getInfos(nestedDirectoryHandle)[0]);
			}

			return null;
		}

		/**
		* Tries to get a file in the given parent folder by name.
		* @param parentGuid The GUID of the parent folder to get.
		* @param folderName The name of the folder to look for.
		* @returns A GUID of the folder if found, otherwise null.
		*/
		public static async tryGetFileAsync(parentGuid: string, fileName: string): Promise<string> {
			const parent = NativeStorageItem.getItem(parentGuid);
			if (NativeStorageFolder.isDirectoryEntry(parent)) {
				const entry = NativeStorageFolder.isPlainName(fileName)
					? await new Promise<WebkitFileSystemEntry>(resolve => parent.getFile(fileName, {}, resolve, () => resolve(null)))
					: null;
				return entry ? JSON.stringify(NativeStorageItem.getInfos(entry)[0]) : null;
			}

			const parentHandle = <FileSystemDirectoryHandle>parent;

			let fileHandle: FileSystemFileHandle = undefined;

			try {
				fileHandle = await parentHandle.getFileHandle(fileName);
			} catch (ex) {
				return null;
			}

			if (fileHandle) {
				return JSON.stringify(NativeStorageItem.getInfos(fileHandle)[0]);
			}

			return null;
		}

		public static async deleteItemAsync(parentGuid: string, itemName: string): Promise<string> {
			try {
				const parentHandle = <FileSystemDirectoryHandle>NativeStorageItem.getItem(parentGuid);

				await parentHandle.removeEntry(itemName, { recursive: true });

				return "OK";
			}
			catch {
				return null;
			}
		}

		public static async getItemsAsync(folderGuid: string): Promise<string> {
			return await NativeStorageFolder.getEntriesAsync(folderGuid, true, true);
		}

		public static async getFoldersAsync(folderGuid: string): Promise<string> {
			return await NativeStorageFolder.getEntriesAsync(folderGuid, false, true);
		}

		public static async getFilesAsync(folderGuid: string): Promise<string> {
			return await NativeStorageFolder.getEntriesAsync(folderGuid, true, false);
		}

		public static async getPrivateRootAsync(): Promise<string> {
			if (!navigator.storage.getDirectory) {
				return null;
			}

			const directory = await navigator.storage.getDirectory();
			if (!directory) {
				return null;
			}

			const info = NativeStorageItem.getInfos(directory)[0];
			return JSON.stringify(info);
		}

		private static async getEntriesAsync(guid: string, includeFiles: boolean, includeDirectories: boolean): Promise<string> {
			const folder = NativeStorageItem.getItem(guid);
			if (NativeStorageFolder.isDirectoryEntry(folder)) {
				return JSON.stringify(NativeStorageItem.getInfos(...await NativeStorageFolder.readEntriesAsync(folder, includeFiles, includeDirectories)));
			}

			const folderHandle = <FileSystemDirectoryHandle>folder;

			var entries: FileSystemHandle[] = [];

			// Default to "modern" implementation
			if (folderHandle.values) {
				for await (var entry of folderHandle.values()) {
					entries.push(entry);
				}
			}
			else {
				for await (var handle of folderHandle.getEntries()) {
					entries.push(handle);
				}
			}

			var filteredHandles: FileSystemHandle[] = [];

			// Filter
			for (var handle of entries) {
				if (handle.kind == "file" && includeFiles) {
					filteredHandles.push(handle);
				}
				else if (handle.kind == "directory" && includeDirectories) {
					filteredHandles.push(handle);
				}
			}

			// Get infos
			var infos = NativeStorageItem.getInfos(...filteredHandles);
			var json = JSON.stringify(infos);
			return json;
		}

		// A folder dropped in a browser without getAsFileSystemHandle (Safari, Firefox) is a WebkitFileSystemDirectoryEntry: it can be read, not changed.
		private static isDirectoryEntry(item: FileSystemHandle | WebkitFileSystemEntry | File): item is WebkitFileSystemDirectoryEntry {
			return item && typeof (item as WebkitFileSystemDirectoryEntry).createReader === "function";
		}

		// The entries API resolves paths ("..", "a/b", "/"), which a folder handle doesn't: take names only.
		private static isPlainName(name: string): boolean {
			return name.length > 0 && name !== "." && name !== ".." && name.indexOf("/") < 0;
		}

		// The file entries are kept as they are and opened only when read (NativeStorageItem.getFile), so one file that can't be opened
		// doesn't fail the listing.
		private static async readEntriesAsync(folder: WebkitFileSystemDirectoryEntry, includeFiles: boolean, includeDirectories: boolean): Promise<WebkitFileSystemEntry[]> {
			const reader = folder.createReader();
			const results: WebkitFileSystemEntry[] = [];

			// readEntries returns the entries in batches, and an empty batch at the end.
			while (true) {
				const batch = await new Promise<WebkitFileSystemEntry[]>((resolve, reject) => reader.readEntries(resolve, reject));
				if (batch.length === 0) {
					return results;
				}

				for (const entry of batch) {
					if ((entry.isFile && includeFiles) || (entry.isDirectory && includeDirectories)) {
						results.push(entry);
					}
				}
			}
		}
	}
}
