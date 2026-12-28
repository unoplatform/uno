// eslint-disable-next-line @typescript-eslint/no-namespace
namespace Windows.Storage {

	type Entries = Emscripten.IdbfsEntries;
	type Callback = Emscripten.IdbfsCallback;

	/**
	 * Makes IDBFS safe when several tabs, or several apps on one origin, use the same IndexedDB.
	 * On its own, IDBFS makes IndexedDB equal to this tab's memory, which undoes what the others saved.
	 * */
	export class SharedIdbfs {
		/** What this tab last loaded or saved, per mounted folder. Only differences from it are saved. */
		private static readonly _synced = new WeakMap<Emscripten.Mount, Entries>();

		public static install(): void {
			if (typeof IDBFS === 'undefined') {
				return;
			}

			const mirror = IDBFS.syncfs;

			// FS.syncfs calls this for every mounted folder, also when the app itself calls FS.syncfs.
			IDBFS.syncfs = (mount, populate, callback) => {
				if (populate) {
					SharedIdbfs.load(mount, callback);
				} else if (SharedIdbfs._synced.has(mount)) {
					SharedIdbfs.save(mount, callback);
				} else {
					// Never loaded, so there's nothing to compare with.
					mirror(mount, populate, callback);
				}
			};
		}

		private static load(mount: Emscripten.Mount, callback: Callback): void {
			if (!SharedIdbfs._synced.has(mount)) {
				// If loading fails, saving must not delete the files this tab couldn't see.
				SharedIdbfs._synced.set(mount, {});
			}

			IDBFS.getLocalSet(mount, (localError, local) => {
				if (localError) {
					return callback(localError);
				}

				IDBFS.getDB(mount.mountpoint, (dbError, db) => {
					if (dbError) {
						return callback(dbError);
					}

					const loaded: Entries = {};
					const folders: string[] = [];
					let firstError: any = null;

					const loadEntry = (path: string, entry: Emscripten.IdbfsEntry) => {
						const isUpToDate = SharedIdbfs.isSame(local.entries[path], entry);
						delete local.entries[path];

						const onLoaded: Callback = error => {
							if (error) {
								firstError = firstError || error;
								return;
							}

							loaded[path] = { timestamp: entry.timestamp };
							if (FS.isDir(entry.mode)) {
								folders.push(path);
							}
						};

						if (isUpToDate) {
							onLoaded();
						} else {
							SharedIdbfs.ensureParent(path, mount, loaded);
							IDBFS.storeLocalEntry(path, entry, onLoaded);
						}
					};

					const complete = () => {
						// What's left is not in IndexedDB.
						Object.keys(local.entries).sort().reverse().forEach(path => IDBFS.removeLocalEntry(path, error => firstError = firstError || error));

						// Loading a file changed the timestamp of its folder.
						IDBFS.getLocalSet(mount, (_, current) => folders.forEach(path => loaded[path] = current.entries[path] || loaded[path]));

						SharedIdbfs._synced.set(mount, SharedIdbfs.withoutRebuiltFiles(loaded));
						callback(firstError);
					};

					try {
						// The entries are sorted by path, so a folder comes before what's in it.
						const request = db.transaction([IDBFS.DB_STORE_NAME], "readonly").objectStore(IDBFS.DB_STORE_NAME).openCursor();
						request.onerror = () => callback(request.error);
						request.onsuccess = () => {
							const cursor = request.result;

							if (cursor) {
								loadEntry(cursor.key as string, cursor.value);
								cursor.continue();
							} else {
								complete();
							}
						};
					} catch (error) {
						callback(error);
					}
				});
			});
		}

		private static save(mount: Emscripten.Mount, callback: Callback): void {
			IDBFS.getDB(mount.mountpoint, (dbError, db) => {
				if (dbError) {
					return callback(dbError);
				}

				// From here on, everything is read in one go: the app can't change files in between.
				IDBFS.getLocalSet(mount, (localError, local) => {
					if (localError) {
						return callback(localError);
					}

					SharedIdbfs.withoutRebuiltFiles(local.entries);

					const synced = { ...SharedIdbfs._synced.get(mount) };
					const changed = Object.keys({ ...synced, ...local.entries }).filter(path => !SharedIdbfs.isSame(local.entries[path], synced[path]));

					if (changed.length === 0) {
						return callback(null);
					}

					changed.forEach(path => SharedIdbfs.includeWholeDatabase(path, local.entries, synced));

					try {
						// Saves the differences in a single transaction.
						IDBFS.reconcile(local, { type: "remote", db, entries: synced }, error => {
							if (!error) {
								SharedIdbfs._synced.set(mount, local.entries);
							}

							callback(error);
						});
					} catch (error) {
						callback(error);
					}
				});
			});
		}

		private static isSame(a: Emscripten.IdbfsEntry, b: Emscripten.IdbfsEntry): boolean {
			return !!a && !!b && a.timestamp.getTime() === b.timestamp.getTime();
		}

		/** One tab may have deleted a folder while another one added a file to it. */
		private static ensureParent(path: string, mount: Emscripten.Mount, loaded: Entries): void {
			const parent = path.substring(0, path.lastIndexOf("/"));

			if (parent !== mount.mountpoint && !loaded[parent]) {
				try {
					FS.mkdirTree(parent);
				} catch {
					// Storing the file fails too, and reports it.
				}
			}
		}

		/**
		 * The files of a SQLite database only fit together if they come from the same tab, a mix corrupts it.
		 * So when one of them changed, all of them are saved, and those this tab doesn't have are deleted.
		 * */
		private static includeWholeDatabase(path: string, local: Entries, synced: Entries): void {
			const database = path.replace(/-(journal|wal|shm)$/, "");

			if (SharedIdbfs.isSqliteDatabase(database)) {
				for (const file of ["", "-journal", "-wal", "-shm"].map(suffix => database + suffix)) {
					if (local[file]) {
						delete synced[file];
					} else {
						synced[file] = local[database];
					}
				}
			}
		}

		/** Just opening a SQLite database creates a -shm and an empty -wal file, and it doesn't need them the next time. */
		private static withoutRebuiltFiles(entries: Entries): Entries {
			for (const path of Object.keys(entries)) {
				const isRebuilt = path.endsWith("-shm") || (path.endsWith("-wal") && SharedIdbfs.getContents(path).length === 0);

				if (isRebuilt && SharedIdbfs.isSqliteDatabase(path.slice(0, -4))) {
					delete entries[path];
				}
			}

			return entries;
		}

		private static isSqliteDatabase(path: string): boolean {
			return String.fromCharCode(...SharedIdbfs.getContents(path).subarray(0, 15)) === "SQLite format 3";
		}

		/** The bytes of a file, without copying them. Empty if there's no such file. */
		private static getContents(path: string): Uint8Array | Int8Array {
			try {
				const { contents, usedBytes } = FS.lookupPath(path, {}).node;

				// It's an Int8Array when .NET or native code wrote the file.
				if (contents instanceof Uint8Array || contents instanceof Int8Array) {
					return contents.subarray(0, usedBytes);
				}
			} catch {
				// There's no such file.
			}

			return new Uint8Array(0);
		}
	}
}
