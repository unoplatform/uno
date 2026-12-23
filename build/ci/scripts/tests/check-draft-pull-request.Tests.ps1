BeforeAll {
    $script:Check = Join-Path $PSScriptRoot '../check-draft-pull-request.ps1'

    # Runs the check with GitHub answering $PullRequest, and returns its exit code and output.
    function Invoke-Check([hashtable]$PullRequest, [string]$Reason = 'PullRequest', [string]$Number = '123') {
        $env:BUILD_REASON = $Reason
        $env:SYSTEM_PULLREQUEST_PULLREQUESTNUMBER = $Number
        $env:BUILD_REPOSITORY_NAME = 'unoplatform/uno'
        $answer = $PullRequest | ConvertTo-Json -Depth 5 | ConvertFrom-Json
        Mock Invoke-RestMethod { $answer }.GetNewClosure()

        $global:LASTEXITCODE = 0
        $output = & $script:Check *>&1 | Out-String
        [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = $output }
    }
}

Describe 'check-draft-pull-request.ps1' {
    BeforeEach {
        $script:Saved = @{}
        foreach ($name in 'BUILD_REASON', 'SYSTEM_PULLREQUEST_PULLREQUESTNUMBER', 'BUILD_REPOSITORY_NAME') {
            $script:Saved[$name] = [Environment]::GetEnvironmentVariable($name)
        }
    }

    AfterEach {
        foreach ($name in $script:Saved.Keys) { [Environment]::SetEnvironmentVariable($name, $script:Saved[$name]) }
        $global:LASTEXITCODE = 0
    }

    It 'stops a draft without the label, and names the label' {
        $r = Invoke-Check @{ draft = $true; labels = @(@{ name = 'has-tests' }) }
        $r.ExitCode | Should -Be 1
        $r.Output | Should -Match '##vso\[task\.logissue type=error\].*ci/run-on-draft'
    }

    It 'stops a draft without any label' {
        (Invoke-Check @{ draft = $true; labels = @() }).ExitCode | Should -Be 1
    }

    It 'stops a draft whose label only starts with the same name' {
        (Invoke-Check @{ draft = $true; labels = @(@{ name = 'ci/run-on-draft-later' }) }).ExitCode | Should -Be 1
    }

    It 'builds a draft with the label' {
        (Invoke-Check @{ draft = $true; labels = @(@{ name = 'has-tests' }, @{ name = 'ci/run-on-draft' }) }).ExitCode | Should -Be 0
    }

    It 'builds a pull request that is ready for review' {
        (Invoke-Check @{ draft = $false; labels = @() }).ExitCode | Should -Be 0
        Should -Invoke Invoke-RestMethod -Times 1 -Exactly -ParameterFilter { $Uri -eq 'https://api.github.com/repos/unoplatform/uno/pulls/123' }
    }

    It 'builds when GitHub cannot be read, with a warning' {
        $env:BUILD_REASON = 'PullRequest'
        $env:SYSTEM_PULLREQUEST_PULLREQUESTNUMBER = '123'
        Mock Invoke-RestMethod { throw 'API rate limit exceeded' }
        $global:LASTEXITCODE = 0
        $output = & $script:Check *>&1 | Out-String
        $LASTEXITCODE | Should -Be 0
        $output | Should -Match '##vso\[task\.logissue type=warning\].*API rate limit exceeded'
    }

    It 'does not ask GitHub outside of pull requests' {
        (Invoke-Check @{ draft = $true; labels = @() } -Reason 'IndividualCI' -Number '').ExitCode | Should -Be 0
        Should -Invoke Invoke-RestMethod -Times 0 -Exactly
    }
}

Describe 'the pipeline' {
    BeforeAll {
        $script:Stages = Get-Content -Raw (Join-Path $PSScriptRoot '../../.azure-devops-stages.yml')
        $script:RuntimeStages = Get-Content -Raw (Join-Path $PSScriptRoot '../../tests/.azure-devops-tests-runtime-stages.yml')
    }

    It 'runs the check in the Setup stage' {
        ($script:Stages -split '(?m)^- stage: ')[1] | Should -Match 'check-draft-pull-request\.ps1'
    }

    # A stage that doesn't wait for Setup would still run for a draft.
    It 'has no stage that starts without waiting for another one' {
        $first, $rest = @(($script:Stages, $script:RuntimeStages) | ForEach-Object { ($_ -split '(?m)^- stage: ') | Select-Object -Skip 1 })
        $first | Should -Match '^Setup\b'
        $rest | Where-Object { $_ -notmatch '(?m)^  dependsOn:[ \t]*(?:\r?\n[ \t]+- \w+|\w+)' } | ForEach-Object { ($_ -split '\s')[0] } | Should -BeNullOrEmpty
    }
}
