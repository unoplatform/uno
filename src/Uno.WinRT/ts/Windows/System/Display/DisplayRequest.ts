interface Navigator {
	wakeLock : WakeLock;
}

enum WakeLockType {
	screen = "screen",
};

interface WakeLock {
	request(type: WakeLockType): Promise<WakeLockSentinel>;
};

interface WakeLockSentinel {    
	release(): Promise<void>;	
};

namespace Windows.System.Display {

	export class DisplayRequest {
		private static activeScreenLockPromise: Promise<WakeLockSentinel>;
		private static isScreenLockRequested = false;

		// The browser releases the screen wake lock when the page becomes hidden,
		// so it has to be requested again when the page becomes visible.
		private static readonly onVisibilityChanged = () => {
			if (DisplayRequest.isScreenLockRequested && document.visibilityState === "visible") {
				DisplayRequest.requestScreenLock();
			}
		};

		public static activateScreenLock() {
			DisplayRequest.isScreenLockRequested = true;
			document.addEventListener("visibilitychange", DisplayRequest.onVisibilityChanged);
			DisplayRequest.requestScreenLock();
		}

		private static requestScreenLock() {
			// Release the previous sentinel so that re-requesting never leaves a lock held.
			DisplayRequest.releaseScreenLock();
			if (navigator.wakeLock) {
				DisplayRequest.activeScreenLockPromise = navigator.wakeLock.request(WakeLockType.screen);
				DisplayRequest.activeScreenLockPromise.catch(
					reason => console.log("Could not acquire screen lock (" + reason + ")"));
			} else {
				console.log("Wake Lock API is not available in this browser.");
			}
		}

		public static deactivateScreenLock() {
			DisplayRequest.isScreenLockRequested = false;
			DisplayRequest.releaseScreenLock();
		}

		private static releaseScreenLock() {
			if (DisplayRequest.activeScreenLockPromise) {
				DisplayRequest.activeScreenLockPromise.then(sentinel => sentinel.release(), () => { });
				DisplayRequest.activeScreenLockPromise = null;
			}
		}
	}
}
