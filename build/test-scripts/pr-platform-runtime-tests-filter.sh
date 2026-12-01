#!/bin/bash
# Prints the base64 runtime-test filter a platform lane uses on a pull request, or nothing when the full
# suite should run. Keep the condition in step with the templates, which run a single group on pull requests.

if [ "$BUILD_REASON" != "PullRequest" ]; then
	exit 0
fi

grep -v '^#' "$BUILD_SOURCESDIRECTORY/build/ci/tests/pr-platform-runtime-tests.txt" \
	| tr -d '\r' \
	| sed '/^[[:space:]]*$/d' \
	| paste -sd '|' - \
	| base64 \
	| tr -d '\n'
