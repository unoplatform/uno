#!/bin/bash
# Prints the base64 runtime-test filter that limits a lane other than Win32 to the tests reaching platform code
# (PlatformTestScope in Uno.UI.RuntimeTests) on a pull request, or nothing on CI builds, which run every test.

if [ "$BUILD_REASON" = "PullRequest" ]; then
	printf 'scope:platform' | base64
fi
