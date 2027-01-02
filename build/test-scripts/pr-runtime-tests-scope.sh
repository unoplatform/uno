#!/bin/bash
# Prints the base64 runtime-test filter that limits a lane other than Win32 to the tests reaching platform code
# (PlatformTestScope in Uno.UI.RuntimeTests) on a pull request into master or stacked on a dev/* branch, or nothing
# otherwise: CI builds, pull requests into release or servicing branches, and pull requests labeled ci/run-all-tests
# run every test.

if [ "$BUILD_REASON" != "PullRequest" ]; then
	exit 0
fi

targetBranch="${SYSTEM_PULLREQUEST_TARGETBRANCH#refs/heads/}"
if [ -n "$targetBranch" ] && [ "$targetBranch" != "master" ] && [[ "$targetBranch" != dev/* ]]; then
	echo "Pull request into '$targetBranch': running every runtime test." >&2
	exit 0
fi

fullSuiteLabel='ci/run-all-tests'
if [ -n "$SYSTEM_PULLREQUEST_PULLREQUESTNUMBER" ]; then
	repository="${BUILD_REPOSITORY_NAME:-unoplatform/uno}"
	# Unauthenticated (60 calls an hour per IP): if the read fails, the scope applies and the label is ignored.
	if labels=$(curl -fsS --max-time 20 -H 'User-Agent: uno-ci-test-scope' -H 'Accept: application/vnd.github+json' \
		"https://api.github.com/repos/$repository/issues/$SYSTEM_PULLREQUEST_PULLREQUESTNUMBER/labels?per_page=100"); then
		if printf '%s' "$labels" | grep -q "\"name\": *\"$fullSuiteLabel\""; then
			echo "The pull request has the '$fullSuiteLabel' label: running every runtime test." >&2
			exit 0
		fi
	else
		echo "##vso[task.logissue type=warning]Unable to read the pull request's labels, so '$fullSuiteLabel' is ignored." >&2
	fi
fi

printf 'scope:platform' | base64
