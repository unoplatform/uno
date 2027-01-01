BeforeAll {
	Import-Module "$PSScriptRoot/../WinUISync.psm1" -Force
	Import-Module "$PSScriptRoot/../PortComparison.psm1" -Force
	. "$PSScriptRoot/TestRepos.ps1"

	function Compare-Snippet {
		param([string]$Cpp, [string]$Cs, [string]$CppName = 'Foo_Partial.cpp', [string]$CsName = 'Foo.partial.mux.cs')
		Compare-Port -Upstream @([pscustomobject]@{ Path = $CppName; Text = $Cpp }) -Uno @([pscustomobject]@{ Path = $CsName; Text = $Cs })
	}
}

Describe 'Compare-Port' {
	It 'accepts an idiomatic rewrite with the same logic' {
		$r = Compare-Snippet @'
_Check_return_ HRESULT Foo::BarImpl(_In_ INT index, _Out_ BOOLEAN* pResult)
{
	HRESULT hr = S_OK;
	// a brace in a comment {
	IFC(EnsureThings(L"}"));
	for (int i = 0; i < 5; i++)
	{
		if (i == index && m_ready) { *pResult = TRUE; }
	}
Cleanup:
	RRETURN(hr);
}
'@ @'
partial class Foo
{
	internal bool Bar(int index)
	{
		EnsureThings("}");
		var result = false;
		for (var i = 0; i < 5; i++)
		{
			if (i == index && m_ready)
			{
				result = true;
			}
		}
		return result;
	}
}
'@
		$r.Methods.Count | Should -Be 1
		$r.Methods[0].Name | Should -Be 'Foo::BarImpl'
		$r.Methods[0].Status | Should -Be 'same'
		$r.Methods[0].UnoLocation | Should -Be 'Foo.partial.mux.cs:3'
	}

	It 'reports a dropped condition, and whether it is marked' {
		$cpp = "void Foo::A()`n{`n`tif (x && y) { Go(300); }`n}`nvoid Foo::B()`n{`n`tif (x && y) { Go(300); }`n}"
		$cs = "partial class Foo`n{`n`tvoid A()`n`t{`n`t`tif (x) { Go(200); }`n`t}`n`n`tvoid B()`n`t{`n`t`t// TODO Uno: y is not available`n`t`tif (x) { Go(300); }`n`t}`n}"

		$r = Compare-Snippet $cpp $cs

		$r.Methods[0].Status | Should -Be 'differs'
		$r.Methods[0].Detail | Should -Match '&& 1 -> 0'
		$r.Methods[0].Detail | Should -Match '300'
		$r.Methods[1].Status | Should -Be 'marked'
	}

	It 'recognizes the marker <Marker>' -ForEach @(@{ Marker = 'TODO Uno: x' }, @{ Marker = 'UNO TODO: x' }, @{ Marker = 'Uno specific: x' }) {
		$r = Compare-Snippet 'void Foo::A() { if (x) { Go(); } }' "class Foo`n{`n`tvoid A()`n`t{`n`t`t//$Marker`n`t`tGo();`n`t}`n}"

		$r.Methods[0].Status | Should -Be 'marked'
		$r.UnoFiles[0].Markers | Should -Be 1
	}

	It 'reports missing and compiled out methods' {
		$r = Compare-Snippet "void Foo::Gone()`n{`n`tGo();`n}`nvoid Foo::Off()`n{`n`tGo();`n}" "partial class Foo`n{`n#if !HAS_UNO`n`tvoid Off()`n`t{`n`t`tGo();`n`t}`n#endif`n}"

		($r.Methods | ForEach-Object { "$($_.Name)=$($_.Status)" }) | Should -Be @('Foo::Gone=missing', 'Foo::Off=off')
		$r.Methods[0].Line | Should -Be 1
		$r.Methods[0].Lines | Should -Be 4
	}

	It 'compares only the code that runs when part of a method is compiled out' {
		$r = Compare-Snippet "void Foo::A()`n{`n`tif (x) { Go(); }`n}" "partial class Foo`n{`n`tvoid A()`n`t{`n#if !HAS_UNO`n`t`tif (x) { Go(); }`n#endif`n`t}`n}"

		$r.Methods[0].Status | Should -Be 'marked'
	}

	It 'does not let a member of another type stand in for a missing one' {
		$r = Compare-Snippet "void FooPeer::GetChildrenCore() { Go(); }`nvoid BarPeer::GetChildrenCore() { Go(); }" "class FooPeer { }`nclass BarPeer { void GetChildrenCore() { Go(); } }"

		($r.Methods | ForEach-Object Status) | Should -Be @('missing', 'same')
	}

	It 'matches core classes, accessors and header inline methods' {
		$header = @'
class __declspec(novtable) CFoo final : public CBar
{
public:
	CFoo(int x) : m_x{x}, m_y(2) { Init(); }
	bool IsReady() const { return m_ready; }
	virtual ~CFoo() { Close(); }
	enum class Kind { One, Two };
	void NotDefinedHere();
private:
	int m_x{};
};
HRESULT Foo::get_Spacing(DOUBLE* value) { return S_OK; }
HRESULT Foo::add_Opened(IHandler* handler) { return S_OK; }
'@
		$r = Compare-Snippet $header "partial class Foo`n{`n`tpublic event EventHandler Opened;`n`tinternal Foo(int x) { Init(); }`n`tinternal bool IsReady => m_ready;`n`tpublic partial double Spacing { get; set; }`n}" -CppName 'Foo.h'

		($r.Methods | ForEach-Object { "$($_.Name)=$($_.Status)" }) | Should -Be @('CFoo::CFoo=differs', 'CFoo::IsReady=same', 'Foo::get_Spacing=same', 'Foo::add_Opened=same')
	}

	It 'reads past pragmas, partial class macros and braces in initializer lists' {
		$cpp = "#pragma warning(disable:4267) // '='`n#define TWO_LINES(x) \`n    { x`nnamespace DirectUI`n{`n`tPARTIAL_CLASS(Foo)`n`t{`n`tpublic:`n`t`tFoo(int a) : m_a({ a }), m_b{ a }`n`t`t{`n`t`t}`n`t`tbool B() { return true; }`n`t};`n}"
		$r = Compare-Snippet $cpp "class Foo`n{`n`tFoo(int a) { }`n`tbool B() => true;`n}"

		($r.Methods | ForEach-Object { "$($_.Name)=$($_.Status)" }) | Should -Be @('Foo::Foo=same', 'Foo::B=same')
		$r.Unreadable.Count | Should -Be 0
	}

	It 'does not take an rvalue reference for a condition' {
		$r = Compare-Snippet 'void Foo::A(Bar&& bar) { if (auto&& x = Get()) { Go(); } if (auto && y = Get()) { Go(); } }' 'class Foo { void A() { if (Get() is { } x) { Go(); } if (Get() is { } y) { Go(); } } }'

		$r.Methods[0].Status | Should -Be 'same'
	}

	It 'only checks that generated accessors and events exist' {
		$cpp = "HRESULT FooGenerated::get_Spacing(DOUBLE* v) { if (v) { Go(); } }`nHRESULT FooFactory::get_SpacingProperty(IDP** v) { Go(); }`nHRESULT FooGenerated::EventAddHandlerByIndex() { Go(); }`nHRESULT FooGenerated::get_Gone(DOUBLE* v) { Go(); }`nHRESULT FooGenerated::remove_Opened(int t) { if (t) { Go(); } }"
		$r = Compare-Snippet $cpp "partial class Foo`n{`n`t[GeneratedDependencyProperty(DefaultValue = 0d)]`n`tpublic partial double Spacing { get; set; }`n`tpublic event EventHandler Opened { add { Go(); } remove { Go(); } }`n}" -CppName 'Foo.g.cpp'

		($r.Methods | ForEach-Object { "$($_.Name)=$($_.Status)" }) | Should -Be @('FooGenerated::get_Spacing=same', 'FooFactory::get_SpacingProperty=same', 'FooGenerated::get_Gone=missing', 'FooGenerated::remove_Opened=same')
	}

	It 'finds free functions in any type' {
		$r = Compare-Snippet "static bool Helper(int x) { return x; }`nstatic bool Lost(int x) { return x; }" 'class Foo { static bool Helper(int x) => x; }'

		($r.Methods | ForEach-Object Status) | Should -Be @('same', 'missing')
	}

	It 'knows members that only the idl or a property name declares' {
		$upstream = @([pscustomobject]@{ Path = 'Foo.cpp'; Text = 'void Foo::A() { Go(); }' }, [pscustomobject]@{ Path = 'Foo.idl'; Text = 'runtimeclass Foo { Double Spacing; }' })
		$cs = "class Foo { void A() { Go(); } double Spacing { get => 1; } static object SpacingProperty { get; } static double GetSpacingDefaultValue() => 1; void OnSpacingPropertyChanged() { Go(); } void Extra() { Go(); } }"

		$r = Compare-Port -Upstream $upstream -Uno @([pscustomobject]@{ Path = 'Foo.cs'; Text = $cs })

		$r.UnoOnly.Name | Should -Be @('Foo.Extra')
		$r.UpstreamFiles | Should -Be @('Foo.cpp')
	}

	It 'skips conversion operators and empty constructors that C# does not need' {
		$r = Compare-Snippet "class Foo`n{`n`tFoo() {}`n`toperator bool() const { return m_x; }`n`tvoid A() { Go(); }`n};" 'class Foo { void A() { Go(); } }' -CppName 'Foo.h'

		$r.Methods.Name | Should -Be @('Foo::A')
	}

	It 'ignores debug-only code on both sides' {
		$r = Compare-Snippet "void Foo::A()`n{`n#ifdef LVB_DEBUG`n`tif (x) { Trace(); }`n#endif`n`tGo();`n}" "class Foo`n{`n`tvoid A()`n`t{`n`t`tGo();`n`t}`n}"

		$r.Methods[0].Status | Should -Be 'same'
	}

	It 'lists Uno-only members that are neither marked nor in a .uno.cs file' {
		$cs = "partial class Foo`n{`n`tvoid A() { Go(); }`n`tvoid Extra() { Go(); }`n`t// Uno specific: needed for X`n`tvoid Marked() { Go(); }`n}"
		(Compare-Snippet 'void Foo::A() { Go(); }' $cs).UnoOnly.Name | Should -Be @('Foo.Extra')
		@((Compare-Snippet 'void Foo::A() { Go(); }' $cs -CsName 'Foo.uno.cs').UnoOnly).Count | Should -Be 0
	}

	It 'counts Uno-specific and compiled out lines per file' {
		$cs = "partial class Foo`n{`n`tvoid A()`n`t{`n`t`tGo();`n#if HAS_UNO`n`t`tExtra();`n#else`n`t`tOriginal();`n#endif`n`t}`n}"
		$file = (Compare-Snippet 'void Foo::A() { Go(); }' $cs).UnoFiles[0]

		$file.UnoLines | Should -Be 1
		$file.OffLines | Should -Be 1
	}

	It 'says so when a file cannot be read to the end' {
		$r = Compare-Snippet "void Foo::A()`n{`n`tif (x) {`n}" 'class Foo { }'

		$r.Unreadable | Should -Be @('Foo_Partial.cpp:2')
	}
}

Describe 'compare-port.ps1' {
	BeforeAll {
		$script:upstream = New-TestUpstream (Join-Path $TestDrive 'up')
		Add-TestCommit $upstream @{
			'src/controls/dev/foo/Foo.cpp'                  = 'void Foo::A() { Go(); } void Foo::B() { Go(); }'
			'src/controls/dev/foo/APITests/FooTests.cpp'    = 'void FooTests::Test() { Go(); }'
			'src/controls/dev/foo/InteractionTests/Foo.cpp' = 'void FooInteraction::Test() { Go(); }'
			'src/dxaml/lib/Single.cpp'                      = 'void Single::A() { Go(); }'
			'src/controls/dev/foo/Helpers.h'                = 'class Lost { void A() { Go(); } void B() { Go(); } };'
			'src/dxaml/lib/Other.cpp'                       = 'void Other::A() { Go(); }'
		} -Tag 'winui3/release/2.0.0' | Out-Null
		$script:uno = Join-Path $TestDrive 'uno'
		New-Item -ItemType Directory -Force "$uno/src/Foo", "$uno/src/Tests" | Out-Null
		[System.IO.File]::WriteAllText("$uno/src/Foo/Foo.mux.cs", 'partial class Foo { void A() { Go(); } } class Single { void A() { Go(); } }')
		[System.IO.File]::WriteAllText("$uno/src/Tests/FooTests.cs", 'class Foo { void B() { Go(); } }')
		[System.IO.File]::WriteAllText("$uno/src/Style.xaml", '<Style />')
		$area = New-TestArea -Id 'foo' -Extra @{
			upstream = [ordered]@{ sources = @('controls/dev/foo', 'dxaml/lib/Single.cpp'); tests = @('controls/dev/foo/APITests') }
			uno      = [ordered]@{ sources = @('src/Foo', 'src/Style.xaml'); tests = @('src/Tests') }
		}
		$script:manifest = Write-TestManifest (Join-Path $TestDrive 'areas') @($area)
	}

	It 'compares the mapped code, without tests, at the latest stable tag' {
		$out = (& "$PSScriptRoot/../compare-port.ps1" -Id foo -UpstreamRepo $upstream -UnoRoot $uno -ManifestPath $manifest) -join "`n"

		$out | Should -Match 'winui3/release/2\.0\.0'
		$out | Should -Match '\| `Foo\.cpp` \| 2 \| 1 \| 0 \| 0 \| 0 \| 1 \|'
		$out | Should -Match '\| `Single\.cpp` \| 1 \| 1 \|'
		$out | Should -Match 'Foo::B'
		$out | Should -Match '- whole type `Lost`, 2 methods \(`Helpers\.h`\)'
		$out | Should -Not -Match 'FooTests|FooInteraction|Other|Style'
	}

	It 'fails for a mapped path that upstream does not have' {
		$area = New-TestArea -Id 'typo' -Extra @{ upstream = [ordered]@{ sources = @('controls/dev/foo', 'dxaml/lib/Singel.cpp') }; uno = [ordered]@{ sources = @('src/Foo') } }
		$typo = Write-TestManifest (Join-Path $TestDrive 'typo') @($area)
		{ & "$PSScriptRoot/../compare-port.ps1" -Id typo -UpstreamRepo $upstream -UnoRoot $uno -ManifestPath $typo } | Should -Throw '*dxaml/lib/Singel.cpp*'
	}

	It 'fails for an area that is not in the manifest' {
		{ & "$PSScriptRoot/../compare-port.ps1" -Id nope -UpstreamRepo $upstream -UnoRoot $uno -ManifestPath $manifest } | Should -Throw "*nope*"
	}
}
