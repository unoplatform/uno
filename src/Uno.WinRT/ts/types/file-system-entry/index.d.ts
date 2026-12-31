// The parts of the File and Directory Entries API (https://wicg.github.io/entries-api/) used to read a dropped folder in browsers without
// getAsFileSystemHandle. TypeScript 4.3's DOM library types DataTransferItem.webkitGetAsEntry() as any and has no entry types; these use
// their own names so that a later DOM library, which declares FileSystemEntry and the others, doesn't conflict with them.

interface WebkitFileSystemEntry {
	readonly isFile: boolean;
	readonly isDirectory: boolean;
	readonly name: string;
	readonly fullPath: string;
}

interface WebkitFileSystemFileEntry extends WebkitFileSystemEntry {
	file(successCallback: (file: File) => void, errorCallback?: (error: DOMException) => void): void;
}

interface WebkitFileSystemDirectoryReader {
	readEntries(successCallback: (entries: WebkitFileSystemEntry[]) => void, errorCallback?: (error: DOMException) => void): void;
}

interface WebkitFileSystemDirectoryEntry extends WebkitFileSystemEntry {
	createReader(): WebkitFileSystemDirectoryReader;
	getFile(path?: string, options?: {}, successCallback?: (entry: WebkitFileSystemEntry) => void, errorCallback?: (error: DOMException) => void): void;
	getDirectory(path?: string, options?: {}, successCallback?: (entry: WebkitFileSystemEntry) => void, errorCallback?: (error: DOMException) => void): void;
}
