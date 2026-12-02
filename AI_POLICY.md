# Uno Platform AI contribution policy

AI tools (LLMs, coding agents, assistants in your editor) are welcome when you contribute to Uno Platform. We use them ourselves. But you are responsible for everything you submit, and we are responsible for everything we merge and ship to the developers who build on Uno Platform.

Reviewing a pull request takes a maintainer's time. Sending AI output that you have not read and understood yourself shifts the work onto them, and we will not accept it.

This policy is modeled on the [Open Home Foundation AI policy](https://github.com/home-assistant/.github/blob/master/AI_POLICY.md).

## The short version

- You may use AI to help you write code, docs, issues and comments.
- You must understand every line you submit and be able to explain it in your own words.
- No autonomous agents: a person opens the pull request or issue, fills in the template and answers questions.
- Answers to maintainer questions come from you, not from an AI.

## Autonomous agents

**We do not accept contributions made by autonomous agents.** We close pull requests and issues that we believe were created without a person driving them, including ones that skip or ignore the issue and pull request templates. We may hide automated comments as spam.

Using an agent to do the work is fine. Letting it open the pull request, write the description and reply to reviewers on its own is not.

## Code and documentation

AI can write code and docs, but a person who understands the result has to be in the loop.

- Read and review all generated code before you open the pull request. Build it, run it and run the tests.
- You should be able to explain every change in your pull request: what it does, why it is needed, and why it is done this way.
- Keep the change focused. Generated "while I was there" refactorings, reformatting and unrelated fixes belong in a separate pull request, or nowhere.
- Pull requests that look like unreviewed AI output are closed without review.

The [pull request template](.github/pull_request_template.md) asks you to confirm this with two checkboxes:

- I understand the code I am submitting and can explain how it works.
- Any generated code has been carefully reviewed for correctness.

## Issues, pull requests and review comments

- Write the pull request description in your own words. If AI helped with the summary, check that it is technically correct.
- Do not let a tool post comments for you without reading them first. Keep comments short and to the point.
- **Do not use AI to answer questions from maintainers.** The substance of your answer must be your own. Using AI to fix grammar or make your text clearer is fine.
- If you want to share something an AI told you, put it in a quote block (`>`), say that it came from an AI, and add your own view on why it matters. Keep it short.

## If English is not your first language

Using AI to improve the grammar or clarity of text you wrote yourself is fine. If you use it to translate, check that the translation says what you mean. You are welcome to include your original text in a collapsed `<details>` block, so maintainers can check the translation if something is unclear.

## Our own AI-assisted work

This policy applies to the Uno Platform team as much as to outside contributors. Many of our own pull requests are written with the help of agents. The person who opens the pull request is its first reviewer: they read the whole diff, check it works, and own it in review, exactly as if they had typed it.

## Our AI tools

We use AI tools to help with code review, issue triage and project housekeeping. They may comment on your pull requests and issues, and like any automated tool, they are sometimes wrong.

Treat an AI review comment like any other review comment. If you think it is wrong, say so; a short explanation is enough. Maintainers always have the final say. If you are not sure, ask a maintainer.

## Enforcement

Contributions that do not follow this policy are closed. Repeated violations can get you blocked from contributing to Uno Platform repositories. If you think your contribution was closed by mistake, reply on it or reach out to a maintainer, and we will take another look.

## Saved replies for maintainers

Maintainers can use these replies when closing a pull request or issue under this policy.

### Unreviewed AI output

> Thanks for your interest in Uno Platform. We are closing this pull request because it looks like AI-generated code that was not reviewed and understood before it was submitted. AI tools are welcome, but you need to be able to explain every change you send us. See our [AI contribution policy](https://github.com/unoplatform/uno/blob/master/AI_POLICY.md). You are welcome to open a new, focused pull request once you have reviewed the change yourself.

### Autonomous agent

> We are closing this because it appears to have been created by an autonomous agent, which our [AI contribution policy](https://github.com/unoplatform/uno/blob/master/AI_POLICY.md) does not allow. If a person is behind this contribution, please open a new pull request (or issue) yourself, fill in the template, and describe the change in your own words.

### AI-generated answers to review questions

> Please answer review questions in your own words rather than with AI-generated text. We need to know that you understand the change, as described in our [AI contribution policy](https://github.com/unoplatform/uno/blob/master/AI_POLICY.md). Using AI to fix grammar or translate is fine.
