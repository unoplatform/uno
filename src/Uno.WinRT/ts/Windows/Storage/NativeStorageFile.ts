namespace Uno.Storage {

	export class NativeStorageFile {

		public static async getBasicPropertiesAsync(guid: string): Promise<string> {
			const file = await NativeStorageItem.getFile(guid);
			var propertyString = "";
			propertyString += file.size;
			propertyString += "|";
			propertyString += file.lastModified;
			return propertyString;
		}

		public static async isSameEntryAsync(guid: string, otherGuid: string): Promise<boolean> {
			const item = NativeStorageItem.getItem(guid);
			const other = NativeStorageItem.getItem(otherGuid);

			if (item instanceof FileSystemFileHandle && other instanceof FileSystemFileHandle) {
				return await item.isSameEntry(other);
			}

			return !!item && item === other;
		}
	}
}
