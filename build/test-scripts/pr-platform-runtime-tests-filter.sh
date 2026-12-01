#!/bin/bash
# Prints the base64 runtime-test filter a platform lane uses on a pull request into master, or nothing when
# the full suite should run. Set UNO_FULL_RUNTIME_TESTS=true at queue time to run everything.

if [ "$BUILD_REASON" != "PullRequest" ] \
	|| [ "${SYSTEM_PULLREQUEST_TARGETBRANCH#refs/heads/}" != "master" ] \
	|| [ "$UNO_FULL_RUNTIME_TESTS" = "true" ]; then
	exit 0
fi

grep -v '^#' "$BUILD_SOURCESDIRECTORY/build/ci/tests/pr-platform-runtime-tests.txt" \
	| tr -d '\r' \
	| sed '/^[[:space:]]*$/d' \
	| paste -sd '|' - \
	| base64 \
	| tr -d '\n'
