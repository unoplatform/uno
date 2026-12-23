// eslint-disable-next-line @typescript-eslint/no-namespace
namespace Windows.Storage {

	export class ApplicationDataContainer {

		private static buildStorageKey(locality: string, key: string): string {
			return `UnoApplicationDataContainer_${locality}_${key}`;
		}
		private static buildStoragePrefix(locality: string): string {
			return `UnoApplicationDataContainer_${locality}_`;
		}

		/**
		 * Gets a value from localStorage, or null when the key is not there
		 * */
		private static tryGetValue(locality: string, key: string): string | null {
			return localStorage.getItem(ApplicationDataContainer.buildStorageKey(locality, key));
		}

		/**
		 * Set a value to localStorage
		 * */
		private static setValue(locality: string, key: string, value: string): boolean {
			try {
				const storageKey = ApplicationDataContainer.buildStorageKey(locality, key);

				localStorage.setItem(storageKey, value);
			} catch (e) {
				// Usually the storage quota of the origin: the value was not stored.
				console.error(`ApplicationDataContainer.setValue failed: ${e}`);
				return false;
			}

			return true;
		}

		/**
		 * Gets every key of a locality in a single call
		 * */
		private static getKeys(locality: string): string[] {
			const prefix = ApplicationDataContainer.buildStoragePrefix(locality);
			const keys: string[] = [];

			try {
				for (let i = 0; i < localStorage.length; i++) {
					const storageKey = localStorage.key(i);

					if (storageKey.startsWith(prefix)) {
						keys.push(storageKey.substr(prefix.length));
					}
				}
			} catch (e) {
				throw `ApplicationDataContainer.getKeys failed: ${e}`;
			}

			return keys;
		}

		/**
		 * Gets every key and value of a locality in a single call, as [key, value, key, value, ...]
		 * */
		private static getEntries(locality: string): string[] {
			const prefix = ApplicationDataContainer.buildStoragePrefix(locality);
			const entries: string[] = [];

			try {
				for (let i = 0; i < localStorage.length; i++) {
					const storageKey = localStorage.key(i);

					if (storageKey.startsWith(prefix)) {
						entries.push(storageKey.substr(prefix.length), localStorage.getItem(storageKey));
					}
				}
			} catch (e) {
				throw `ApplicationDataContainer.getEntries failed: ${e}`;
			}

			return entries;
		}

		/**
		 * Determines if a key is contained in localStorage
		 * */
		private static containsKey(locality: string, key: string): boolean {
			const storageKey = ApplicationDataContainer.buildStorageKey(locality, key);

			try {
				return localStorage.hasOwnProperty(storageKey);
			} catch (e) {
				throw `ApplicationDataContainer.containsKey failed: ${e}`;
			}
		}

		/**
		 * Determines the number of items contained in localStorage
		 * */
		private static getCount(locality: string): number {
			let count = 0;
			const prefix = ApplicationDataContainer.buildStoragePrefix(locality);

			try {
				for (let i = 0; i < localStorage.length; i++) {
					const storageKey = localStorage.key(i);

					if (storageKey.startsWith(prefix)) {
						count++;
					}
				}
			} catch (e) {
				console.debug(`ApplicationDataContainer.getCount failed: ${e}`);
			}

			return count;
		}

		/**
		 * Clears items contained in localStorage
		 * */
		private static clear(locality: string) {
			const prefix = ApplicationDataContainer.buildStoragePrefix(locality);

			const itemsToRemove: string[] = [];

			try {
				for (let i = 0; i < localStorage.length; i++) {
					const storageKey = localStorage.key(i);

					if (storageKey.startsWith(prefix)) {
						itemsToRemove.push(storageKey);
					}
				}

				for (const item in itemsToRemove) {
					localStorage.removeItem(itemsToRemove[item]);
				}
			} catch (e) {
				throw `ApplicationDataContainer.clear failed: ${e}`;
			}
		}

		/**
		 * Removes an item contained in localStorage
		 * */
		private static remove(locality: string, key: string): boolean {
			const storageKey = ApplicationDataContainer.buildStorageKey(locality, key);

			let remove = false;

			try {
				remove = localStorage.hasOwnProperty(storageKey);
			} catch (e) {
				remove = false;
				console.debug(`ApplicationDataContainer.remove failed: ${e}`);
			}

			if (remove) {
				localStorage.removeItem(storageKey);
			}

			return remove;
		}

	}
}
