'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const config = require('./config');
const { CHECKS, findCheck } = require('./checks');
const { PR_TYPES, parsePrType } = require('./pr-type');
const issueLinked = require('./checks/issue-linked');
const prType = require('./checks/pr-type');
const testsChanged = require('./checks/tests-changed');
const breakingChange = require('./checks/breaking-change');
const title = require('./checks/title');
const mergeable = require('./checks/mergeable');
const targetBranch = require('./checks/target-branch');
const forbiddenFiles = require('./checks/forbidden-files');
const publicApiDocs = require('./checks/public-api-docs');
const ci = require('./checks/ci');
const screenshots = require('./checks/screenshots');

function ctx({ body = '## PR Type:\n- [x] 🐞 Bugfix', title: t = 'fix: Something', files = [], baseRef = 'master', stackParent = null, mergeable: m = true, mergeableState = 'clean', ciState = { state: 'success', failed: [] }, contents = {} } = {}) {
	return {
		pr: { number: 1, title: t, body, baseRef, mergeable: m, mergeableState },
		files: files.map(f => typeof f === 'string' ? { filename: f, status: 'modified' } : { status: 'modified', ...f }),
		prType: parsePrType(body),
		ci: ciState,
		stackParent,
		config,
		getFileContent: async path => contents[path] ?? null,
	};
}

test('check ids are unique and findCheck accepts id or title', () => {
	const ids = CHECKS.map(c => c.id);
	assert.equal(new Set(ids).size, ids.length);
	assert.equal(findCheck(CHECKS, 'issue-linked').id, 'issue-linked');
	assert.equal(findCheck(CHECKS, 'ISSUE LINKED').id, 'issue-linked');
	assert.equal(findCheck(CHECKS, 'nope'), null);
});

test('issue-linked: accepts #N, owner/repo#N and issue URLs', () => {
	for (const body of [
		'**GitHub Issue:** closes #123',
		'**GitHub Issue:** closes unoplatform/uno-private#2830',
		'Fixes https://github.com/unoplatform/uno/issues/42',
		'related to #7',
	]) {
		assert.equal(issueLinked.evaluate(ctx({ body, files: ['src/a.cs'] })).status, 'pass', body);
	}
});

test('issue-linked: a pull request URL is not an issue', () => {
	assert.equal(issueLinked.evaluate(ctx({ body: 'Follow-up of https://github.com/unoplatform/uno/pull/42', files: ['src/a.cs'] })).status, 'fail');
});

test('issue-linked: fails for the empty template line and refs inside comments', () => {
	assert.equal(issueLinked.evaluate(ctx({ body: '**GitHub Issue:** closes #\n<!-- e.g. closes #123 -->', files: ['src/a.cs'] })).status, 'fail');
	assert.equal(issueLinked.evaluate(ctx({ body: 'Color is &#35;fff and C# rocks', files: ['src/a.cs'] })).status, 'fail');
});

const FEATURE_DOCS = '## PR Type:\n- [x] ✨ Feature\n- [x] 📚 Documentation';
const DOCS_ONLY = '## PR Type:\n- [x] 📚 Documentation';

test('issue-linked: skipped only when every changed file is docs', () => {
	assert.equal(issueLinked.evaluate(ctx({ body: DOCS_ONLY, files: ['doc/articles/a.md'] })).status, 'skip');
	assert.equal(issueLinked.evaluate(ctx({ body: DOCS_ONLY, files: ['src/a.cs', 'doc/articles/a.md'] })).status, 'fail');
	assert.equal(issueLinked.evaluate(ctx({ body: FEATURE_DOCS, files: ['src/a.cs', 'doc/articles/a.md'] })).status, 'fail');
	assert.equal(issueLinked.evaluate(ctx({ body: '## PR Type:\n- [x] 🐞 Bugfix', files: ['doc/articles/a.md', 'README.md'] })).status, 'skip');
});

test('pr-type: any number of ticked types passes', () => {
	const several = prType.evaluate(ctx({ body: '## PR Type:\n- [x] ✨ Feature\n- [x] 🐞 Bugfix\n- [x] 🪟 WinUI port or alignment\n- [x] 📚 Documentation' }));
	assert.equal(several.status, 'pass');
	assert.equal(several.summary, 'Feature + Bugfix + WinUI port or alignment + Documentation');
	assert.equal(prType.evaluate(ctx({ body: DOCS_ONLY })).status, 'pass');
	assert.equal(prType.evaluate(ctx({ body: '## PR Type:\n- [x] 🐞 Bugfix' })).status, 'pass');
});

test('pr-type: fails without a ticked or kept type', () => {
	const untouched = `## PR Type:\n${PR_TYPES.map(t => `- [ ] ${t.title}`).join('\n')}`;
	assert.equal(prType.evaluate(ctx({ body: untouched })).status, 'fail');
	assert.equal(prType.evaluate(ctx({ body: '## PR Type:\n- [ ] 🐞 Bugfix' })).status, 'pass', 'other boxes deleted');
	assert.equal(prType.evaluate(ctx({ body: 'no template' })).status, 'fail');
});

test('tests-changed: required for bug fixes, features and WinUI ports', () => {
	assert.equal(testsChanged.evaluate(ctx({ files: ['src/Uno.UI/UI/Xaml/Controls/Button.cs'] })).status, 'fail');
	assert.equal(testsChanged.evaluate(ctx({ files: ['src/Uno.UI/a.cs', 'src/Uno.UI.RuntimeTests/Tests/Given_Button.cs'] })).status, 'pass');
	assert.equal(testsChanged.evaluate(ctx({ files: ['src/SamplesApp/UITests.Shared/Foo.xaml'] })).status, 'pass');
	assert.equal(testsChanged.evaluate(ctx({ body: '## PR Type:\n- [x] 🪟 WinUI port or alignment', files: ['src/a.mux.cs'] })).status, 'fail');
	assert.equal(testsChanged.evaluate(ctx({ body: '## PR Type:\n- [x] 🏗️ Build, CI or project automation', files: ['build/a.yml'] })).status, 'skip');
	assert.equal(testsChanged.evaluate(ctx({ body: '## PR Type:\n- [x] ⚡ Performance improvement', files: ['src/a.cs'] })).status, 'skip');
	assert.equal(testsChanged.evaluate(ctx({ files: [{ filename: 'src/Uno.UI.Tests/Old.cs', status: 'removed' }] })).status, 'fail');
});

test('tests-changed: other ticked types do not exempt a feature or bug fix', () => {
	assert.equal(testsChanged.evaluate(ctx({ body: FEATURE_DOCS, files: ['src/Uno.UI/a.cs', 'doc/articles/a.md'] })).status, 'fail');
	assert.equal(testsChanged.evaluate(ctx({ body: FEATURE_DOCS, files: ['src/Uno.UI/a.cs', 'src/Uno.UI.RuntimeTests/T.cs'] })).status, 'pass');
	assert.equal(testsChanged.evaluate(ctx({ body: '## PR Type:\n- [x] ⚡ Performance improvement\n- [x] 🐞 Bugfix', files: ['src/a.cs'] })).status, 'fail');
	assert.equal(testsChanged.evaluate(ctx({ body: DOCS_ONLY, files: ['doc/articles/a.md'] })).status, 'skip');
});

test('breaking-change: needs a description only when ticked', () => {
	const breaking = what => `## What changed? 🚀\n\n<!-- describe -->\n${what}\n\n## PR Type:\n- [x] ✨ Feature\n- [x] 💥 Breaking change`;
	assert.equal(breakingChange.evaluate(ctx({ body: breaking('Removes `Foo`. Use `Bar` instead.') })).status, 'pass');
	assert.equal(breakingChange.evaluate(ctx({ body: breaking('') })).status, 'fail');
	assert.equal(breakingChange.evaluate(ctx({ body: '## PR Type:\n- [x] 🐞 Bugfix' })).status, 'skip');
	assert.equal(breakingChange.evaluate(ctx({ body: breaking('### Breaking change\n\nRemoves `Foo`.\n\n### Migration\n\nUse `Bar`.') })).status, 'pass', 'subsections');
	assert.equal(breakingChange.evaluate(ctx({ body: breaking('### Breaking change') })).status, 'fail', 'only a heading');
	assert.equal(breakingChange.evaluate(ctx({ body: breaking('```shell\n# Update the package\ndotnet restore\n```') })).status, 'pass', 'a # comment in a code fence');
	assert.equal(breakingChange.evaluate(ctx({ body: '```md\n## What changed?\nsample\n```\n' + breaking('') })).status, 'fail', 'a heading in a code fence');
	assert.equal(breakingChange.draftOnFail, false);
});

test('screenshots: asked for only when visual files change', () => {
	const shot = '![After](https://github.com/user-attachments/assets/0f6b1c1e-4a7d-4a52-9d55-1a2b3c4d5e6f)';
	const bugfix = extra => `## Screenshots or recordings 📸\n\n<!-- add them -->\n${extra}\n\n## PR Type:\n- [x] 🐞 Bugfix`;
	for (const file of [
		'src/Uno.UI/UI/Xaml/Controls/Button/Button.xaml',
		'src/Uno.UI.FluentTheme.v2/Resources/Button.xaml',
		'src/Uno.UI/Themes/Generic.xaml',
		'src/Uno.UI.Composition/Composition/Visual.cs',
		'src/Uno.UI.Composition.Skia/Drawing/Renderer.cs',
	]) {
		assert.equal(screenshots.evaluate(ctx({ body: bugfix(''), files: [file] })).status, 'fail', file);
		assert.equal(screenshots.evaluate(ctx({ body: bugfix(shot), files: [file] })).status, 'pass', file);
	}
	for (const file of [
		'src/Uno.UI/UI/Xaml/Controls/Button/Button.cs',
		'src/SamplesApp/UITests.Shared/Foo.xaml',
		'src/Uno.UI.RuntimeTests/Tests/Foo.xaml',
		{ filename: 'src/Uno.UI/Themes/Old.xaml', status: 'removed' },
	]) {
		assert.equal(screenshots.evaluate(ctx({ body: bugfix(''), files: [file] })).status, 'skip', JSON.stringify(file));
	}
	assert.equal(screenshots.draftOnFail, false);
});

test('screenshots: an image inside a code span does not count', () => {
	const files = [{ filename: 'src/Uno.UI/UI/Xaml/Style/Generic/Generic.xaml', status: 'modified' }];
	const status = text => screenshots.evaluate(ctx({ body: `${text}\n\n## PR Type:\n- [x] 🐞 Bugfix`, files })).status;
	const image = '![shot](https://example.com/a.png)';
	assert.equal(status(`\`${image}\``), 'fail');
	assert.equal(status(`\`\`${image}\`\``), 'fail');
	assert.equal(status(`\`\` a \` b ${image}\`\``), 'fail');
	assert.equal(status(`\`\`code\`\` ${image} \`code\``), 'pass');
});

test('screenshots: skipped for types that change no visuals', () => {
	const files = ['src/Uno.UI/Themes/Generic.xaml'];
	assert.equal(screenshots.evaluate(ctx({ body: '## PR Type:\n- [x] 🔄 Refactoring or code style', files })).status, 'skip');
	assert.equal(screenshots.evaluate(ctx({ body: '## PR Type:\n- [x] 🔄 Refactoring or code style\n- [x] 🧪 Tests', files })).status, 'skip');
	assert.equal(screenshots.evaluate(ctx({ body: '## PR Type:\n- [x] 🔄 Refactoring or code style\n- [x] ✨ Feature', files })).status, 'fail');
	assert.equal(screenshots.evaluate(ctx({ body: 'no template', files })).status, 'fail');
});

test('public-api-docs: ticking documentation is not enough, a doc file must change', async () => {
	const files = [{ filename: 'src/Uno.UI/FeatureConfiguration.cs', patch: '+	public static bool NewFlag { get; set; }' }];
	const result = await publicApiDocs.evaluate(ctx({ body: FEATURE_DOCS, files, contents: { 'src/Uno.UI/FeatureConfiguration.cs': 'namespace Uno.UI;' } }));
	assert.equal(result.status, 'fail');
});

test('tests-changed: recognizes test paths without false positives', () => {
	for (const f of ['src/Uno.UI.UnitTests/A.cs', 'src/Uno.UI.RuntimeTests/A.cs', 'build/winui-sync/tests/A.ps1', '.github/scripts/x/a.test.js', 'src/Foo.Tests/A.cs', 'src/SamplesApp/A.cs']) {
		assert.ok(testsChanged.isTestOrSample(f), f);
	}
	for (const f of ['src/Uno.UI/latest.cs', 'src/Uno.UI/Contest/A.cs', 'src/Uno.UI/Attestation.cs']) {
		assert.ok(!testsChanged.isTestOrSample(f), f);
	}
});

test('title: Conventional Commits', () => {
	for (const t of ['fix: Thing', 'feat(listview): Thing', 'feat!: Break', 'fix(reg)!: x', 'ci: Bot', 'chore(deps): bump']) {
		assert.equal(title.evaluate(ctx({ title: t })).status, 'pass', t);
	}
	for (const t of ['Fix thing', 'fix:thing', 'Fix: Thing', 'feature: x', 'fix(): x', '[WIP] fix: x']) {
		assert.equal(title.evaluate(ctx({ title: t })).status, 'fail', t);
	}
});

test('mergeable: conflicts fail, unknown is pending', () => {
	assert.equal(mergeable.evaluate(ctx({ mergeable: true })).status, 'pass');
	assert.equal(mergeable.evaluate(ctx({ mergeable: false, mergeableState: 'dirty' })).status, 'fail');
	assert.equal(mergeable.evaluate(ctx({ mergeable: null, mergeableState: 'unknown' })).status, 'pending');
	assert.equal(mergeable.waivable, false);
});

test('target-branch: master, release/* and stacked PRs', () => {
	assert.equal(targetBranch.evaluate(ctx({ baseRef: 'master' })).status, 'pass');
	assert.equal(targetBranch.evaluate(ctx({ baseRef: 'release/stable/7.0' })).status, 'pass');
	assert.equal(targetBranch.evaluate(ctx({ baseRef: 'dev/x/feature' })).status, 'fail');
	const stacked = targetBranch.evaluate(ctx({ baseRef: 'dev/x/feature', stackParent: { number: 5 } }));
	assert.equal(stacked.status, 'pass');
	assert.match(stacked.summary, /#5/);
});

test('forbidden-files: flags stray files unless removed', () => {
	const result = forbiddenFiles.evaluate(ctx({ files: ['src/crosstargeting_override.props', 'bash.exe.stackdump', 'ancestry_results.tsv', 'x.deb', 'src/a.cs'] }));
	assert.equal(result.status, 'fail');
	assert.match(result.summary, /crosstargeting_override/);
	assert.match(result.summary, /stackdump/);
	assert.match(result.summary, /tsv/);
	assert.match(result.summary, /\.deb/);
	assert.doesNotMatch(result.summary, /a\.cs/);
	assert.equal(forbiddenFiles.evaluate(ctx({ files: [{ filename: 'bash.exe.stackdump', status: 'removed' }] })).status, 'pass');
	assert.equal(forbiddenFiles.evaluate(ctx({ files: ['src/crosstargeting_override.props.sample', '.claude/settings.json'] })).status, 'pass');
	assert.equal(forbiddenFiles.evaluate(ctx({ files: ['.claude/settings.local.json'] })).status, 'fail');
});

test('forbidden-files: a file name cannot inject Markdown', () => {
	const { summary } = forbiddenFiles.evaluate(ctx({ files: ['x`](https://evil.example) .user'] }));
	assert.equal(summary, '`` x`](https://evil.example) .user `` (IDE user settings)');
});

test('public-api-docs: detects added public types and members', () => {
	const patch = [
		'@@ -1,3 +1,9 @@',
		'+public sealed partial class FancyThing',
		'+	public static bool IsEnabled { get; set; }',
		'+	public override string ToString() => "";',
		'+	internal void Hidden() { }',
		'-public class Removed',
		' public class Unchanged',
	].join('\n');
	assert.deepEqual(publicApiDocs.addedPublicApi(patch), ['FancyThing', 'IsEnabled']);
});

test('public-api-docs: detects added constructors and operators', () => {
	const patch = [
		'+	public FancyThing(int size)',
		'+	public static FancyThing operator +(FancyThing a, FancyThing b) => a;',
		'+	public static bool operator ==(FancyThing a, FancyThing b) => true;',
		'+	public static implicit operator FancyThing(int size) => new(size);',
		'+	internal FancyThing()',
	].join('\n');
	assert.deepEqual(publicApiDocs.addedPublicApi(patch), ['FancyThing', 'operator +', 'operator ==', 'FancyThing']);
});

test('public-api-docs: Uno namespace without docs fails, WinUI namespace passes', async () => {
	const files = [{ filename: 'src/Uno.UI/FeatureConfiguration.cs', patch: '+	public static bool NewFlag { get; set; }' }];
	const uno = await publicApiDocs.evaluate(ctx({ files, contents: { 'src/Uno.UI/FeatureConfiguration.cs': 'namespace Uno.UI;\n' } }));
	assert.equal(uno.status, 'fail');
	assert.match(uno.summary, /Uno\.UI.*NewFlag/);
	assert.equal(publicApiDocs.draftOnFail, false);

	const winui = await publicApiDocs.evaluate(ctx({ files, contents: { 'src/Uno.UI/FeatureConfiguration.cs': 'namespace Microsoft.UI.Xaml.Controls\n{' } }));
	assert.equal(winui.status, 'pass');
});

test('public-api-docs: a file that cannot be read is not reported as documented', async () => {
	const files = [{ filename: 'src/Uno.UI/FeatureConfiguration.cs', patch: '+	public static bool NewFlag { get; set; }' }];
	const unreadable = { ...ctx({ files }), getFileContent: async () => null };
	assert.equal((await publicApiDocs.evaluate(unreadable)).status, 'pending');
});

test('public-api-docs: a file whose diff GitHub leaves out is not reported as having no new API', async () => {
	const result = await publicApiDocs.evaluate(ctx({ files: [{ filename: 'src/Uno.UI/Big.cs', additions: 9000 }] }));
	assert.equal(result.status, 'pending');
	const renamed = await publicApiDocs.evaluate(ctx({ files: [{ filename: 'src/Uno.UI/Moved.cs', status: 'renamed', additions: 0 }] }));
	assert.equal(renamed.status, 'skip');
});

test('public-api-docs: docs change or excluded paths', async () => {
	const patch = '+public class X { }';
	const withDocs = await publicApiDocs.evaluate(ctx({ files: [{ filename: 'src/Uno.UI/X.cs', patch }, 'doc/articles/x.md'] }));
	assert.equal(withDocs.status, 'pass');
	const generated = await publicApiDocs.evaluate(ctx({ files: [
		{ filename: 'src/Uno.UI/Generated/3.0.0.0/X.cs', patch },
		{ filename: 'src/Uno.UI.RuntimeTests/X.cs', patch },
		{ filename: 'src/SamplesApp/X.cs', patch },
	] }));
	assert.equal(generated.status, 'skip');
});

test('ci: folds the configured check runs', () => {
	const names = config.ciCheckNames;
	const run = (name, status, conclusion) => ({ name, status, conclusion, url: `https://ci/${name}` });
	assert.equal(ci.summarizeCi([run('Uno.UI - docs', 'completed', 'neutral')], names).state, 'missing', 'CI did not start, only docs reported');
	assert.deepEqual(ci.summarizeCi([run('Uno.UI - docs', 'completed', 'neutral')], names).missing, ['Uno.UI - CI']);
	assert.equal(ci.summarizeCi([run('Uno.UI - CI', 'completed', 'neutral'), run('Uno.UI - docs', 'completed', 'success')], names).state, 'success');
	const docs = run('Uno.UI - docs', 'completed', 'neutral');
	assert.equal(ci.summarizeCi([docs, run('Uno.UI - CI', 'in_progress', null)], names).state, 'pending');
	assert.equal(ci.summarizeCi([docs, run('Uno.UI - CI', 'completed', 'cancelled')], names).state, 'pending');
	assert.equal(ci.summarizeCi([run('Other', 'completed', 'failure')], names).state, 'missing');
	const failed = ci.summarizeCi([run('Uno.UI - CI', 'completed', 'failure'), run('Uno.UI - docs', 'in_progress', null)], names);
	assert.equal(failed.state, 'failure');
	assert.equal(failed.failed.length, 1);

	assert.equal(ci.evaluate(ctx({ ciState: failed })).status, 'fail');
	assert.match(ci.evaluate(ctx({ ciState: failed })).summary, /\[Uno\.UI - CI\]\(https:\/\/ci/);
	assert.equal(ci.evaluate(ctx({ ciState: { state: 'missing', failed: [], missing: ['Uno.UI - CI'] } })).status, 'pending');
	assert.equal(ci.waivable, false);
	assert.equal(ci.draftOnFail, false);
});
