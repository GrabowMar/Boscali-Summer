# Issue tracker

Issues and specs are [GitHub issues](https://github.com/GrabowMar/Boscali-Summer/issues) of this repository. The tracker is public: players file bugs and wishes there.

- Read one: `gh issue view <number> --json number,title,body,labels,comments`
- List: `gh issue list --state open --json number,title,labels`
- Create, comment, label or close: only when the maintainer asked for it. Multi-line text goes in a heredoc.
- Pull requests are not a request surface. They share the number space with issues, so resolve a bare `#42` with `gh pr view 42`, then `gh issue view 42`.
- "Publish to the issue tracker" means: create an issue. "Fetch the ticket" means: read it with its comments.

A player's report names no file. Turn its words into a search first: `./bs find "wingman cannot spawn on the ship"`.

## Triage labels

The five roles use their default names:

| Role and label | Meaning |
|---|---|
| `needs-triage` | the maintainer has to look at it |
| `needs-info` | the reporter has to answer first |
| `ready-for-agent` | specified well enough for an agent to do it alone |
| `ready-for-human` | needs a person: a look in the game, art, a decision |
| `wontfix` | will not be done |

A label the tracker does not have yet is created on first use, with the maintainer's agreement: `gh label create <name>`.
