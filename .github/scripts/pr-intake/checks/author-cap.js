'use strict';

const { pass, fail, skip } = require('./helpers');

const SEARCH = `query($q: String!) {
	search(query: $q, type: ISSUE, first: 100) {
		nodes { ... on PullRequest { number url isDraft baseRefName } }
	}
}`;

module.exports = {
	id: 'author-cap',
	title: 'Ready PRs per author',
	help: 'You have more ready-for-review PRs than the cap. Keep this one as a draft until one of your other PRs merges, convert another one to draft, or stack it on one of your open PRs (`gh stack`): stacked PRs don\'t count. See the [PR guidelines](https://platform.uno/docs/articles/contributing/guidelines/pull-requests.html#how-many-prs-you-can-have-open).',
	waivable: false,
	async evaluate(ctx) {
		const { pr, config } = ctx;
		const counts = base => config.allowedBaseBranches.some(p => p.test(base));
		if (pr.draft) {
			return skip('Drafts don\'t count toward the cap');
		}
		if (!counts(pr.baseRef)) {
			return skip(ctx.stackParent ? `Stacked on #${ctx.stackParent.number}; stacked PRs don't count toward the cap` : 'Doesn\'t target `master` or a release branch');
		}

		const { owner, repo } = ctx.repo;
		const { search } = await ctx.github.graphql(SEARCH, { q: `repo:${owner}/${repo} is:pr is:open draft:false author:${pr.author}` });
		const numbers = new Set(search.nodes.filter(n => n && !n.isDraft && counts(n.baseRefName)).map(n => n.number));
		// The search index lags behind, so a PR that just became ready may be missing.
		numbers.add(pr.number);
		const ready = [...numbers].sort((a, b) => a - b);

		const cap = config.readyPrCap;
		if (ready.length <= cap) {
			return pass(`${ready.length} of ${cap} ready PRs`);
		}
		if (ready.indexOf(pr.number) < cap) {
			return pass(`${ready.length} ready PRs, over the cap of ${cap}; this is one of the oldest ${cap}, so newer ones go to draft`);
		}
		return fail(`${ready.length} ready PRs, the cap is ${cap}: ${ready.map(n => `#${n}`).join(', ')}`);
	},
};
