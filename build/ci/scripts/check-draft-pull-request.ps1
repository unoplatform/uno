<#
.SYNOPSIS
Stops the build of a draft pull request, unless it has the ci/run-on-draft label.

.DESCRIPTION
Runs in the Setup stage, which every other stage waits for. It fails the build instead of skipping the stages, because
GitHub counts a skipped check as passed: the pull request could be marked ready and merged without a build. Azure Pipelines
starts a new build when a pull request is marked ready for review.

"drafts: false" in the pr trigger can't make an exception for a label.

.PARAMETER Label
The label that builds a draft anyway.
#>
param(
    [string]$Label = 'ci/run-on-draft'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($env:BUILD_REASON -ne 'PullRequest') {
    return
}

$repository = if ($env:BUILD_REPOSITORY_NAME) { $env:BUILD_REPOSITORY_NAME } else { 'unoplatform/uno' }

try {
    # Unauthenticated (60 calls an hour per IP), as builds of forks get no secrets.
    $pullRequest = Invoke-RestMethod -Uri "https://api.github.com/repos/$repository/pulls/$env:SYSTEM_PULLREQUEST_PULLREQUESTNUMBER" -TimeoutSec 20 -Headers @{
        'User-Agent' = 'uno-ci-draft-check'
        Accept       = 'application/vnd.github+json'
    }
    $isDraft = [bool]$pullRequest.draft
    $labels = @($pullRequest.labels | ForEach-Object { $_.name })
}
catch {
    $reason = "$($_.Exception.Message)" -replace '\s+', ' '
    Write-Host "##vso[task.logissue type=warning]Unable to check whether the pull request is a draft, so it is built: $reason"
    return
}

if (-not $isDraft) {
    Write-Host 'The pull request is ready for review.'
    return
}

if ($labels -contains $Label) {
    Write-Host "The pull request is a draft with the '$Label' label."
    return
}

Write-Host "##vso[task.logissue type=error]This pull request is a draft, so CI doesn't run. Mark it as ready for review, or ask a maintainer to add the '$Label' label and comment /azp run."
exit 1
