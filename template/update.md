# Update a mod from the template

The procedure each mod's template update skill follows, read from a fresh clone of the template.

The session runs in the mod, at `<mod>`; `<template>` is the clone's path, a full history at the default branch's HEAD.
The mod renamed, pruned and moved the template's files, so there is no merge: each template commit since the mod's is read, translated into the mod's names and places, and applied where it still fits, the user deciding each one.
Talk to the user one improvement per message, in plain words, with your recommendation.

## 1. Read the mod

`<mod>/.template.json` holds what this procedure needs:

- `templateCommit`: the last template commit the mod has.
- `parts`: each optional part, `true` where the mod kept it.
- `names`: each template name (the ID, the camelCase ID, the prefix) and the mod's for it.
- `skills` and `rules`: where the mod keeps them, `.claude/skills` and `.claude/rules` in the template.

The mod's tree must be clean (`git -C <mod> status --porcelain`), so each improvement lands in a commit of its own: settle what is there with the user first.
Ask whether to commit each improvement once applied; invoking the update skill and that yes are the go-ahead `AGENTS.md`'s commit boundary asks for.

**Done when** you hold the four fields, the mod's tree is clean, and the user answered on commits.

## 2. List the template's commits

List the commits since the mod's:

```
git -C <template> log --reverse --no-merges --format='%H %s' <templateCommit>..HEAD
```

Where the clone does not know `templateCommit` (`git -C <template> cat-file -e "<templateCommit>^{commit}"` fails), stop and tell the user.

Sort each commit from its file list (`git -C <template> show --stat <sha>`); one whose list leaves the sort open, a shared file among its files, applies, and step 3 reads its diff:

- **Template-only**: it touches only what no mod has. That is `template/`, the setup wizard (`.claude/skills/gfd-setup`), `LICENSE`, the template's `README.md` (each mod has its own), and `AGENTS.md`'s template-maintenance section. In a commit whose tree holds no `template/update.md` (`git -C <template> cat-file -e <sha>:template/update.md` fails), the update skill (`.claude/skills/gfd-template-update`) is template-only too: mods did not inherit it then. A change to what `template/init.ts` writes into a mod (the README skeleton, `.template.json`, `AGENTS.md`'s Template origin) is the exception: it applies, by hand (step 3).
- **Pruned**: it touches only parts the mod pruned. The manifest at that commit (`git -C <template> show <sha>:template/manifest.ts`) declares each part's files and edits.
- **Applies**: anything else, in whole or in part.

Show the list, one line per commit with its sort, the template-only and pruned ones grouped at the end.

**Done when** every commit since `templateCommit` is sorted.

## 3. Walk each improvement

One commit that applies per message, oldest first.
First write and translate its patch (steps 1 and 2 below). Where `git -C <mod> apply --reverse --check <patch>` passes, the mod already holds its patch, ported by hand before: say so, then present only what step 4 below would apply by hand, or move on to the next commit where there is nothing.
Otherwise say what it improves and what it would change in the mod, and which of its files or lines are left out (template-only, a pruned part); recommend applying or skipping it, and wait for the user: apply, skip, or apply with changes they name.

To apply one:

1. Write its diff, the template-only files left out: `git -C <template> diff --binary --output=<patch> <sha>^ <sha> -- . ':!template' ':!.claude/skills/gfd-setup' ':!README.md' ':!LICENSE'`, plus `':!.claude/skills/gfd-template-update'` where the update skill is template-only in that commit, `<patch>` the absolute path of a temporary file: `git -C` reads a relative one from the repository it names, and a shell redirect writes UTF-16 in Windows PowerShell 5.1.
2. Translate it into the mod, in the paths and the text alike:
   - Each `names` key becomes its value: the ID, the camelCase ID, and the prefix where it starts a name (`gfd-`). The template's own name and slug, `Greenfield Mod Template` and `greenfield-mod-template`, stay as they are.
   - `.claude/skills` and `.claude/rules` become `skills` and `rules`, where those differ.
   - A hunk on a pruned part's file goes, and so does a hunk on a line of a shared file (`AGENTS.md`, `mise.toml`, `lefthook.yml`, a skill) that the manifest's edit for a pruned part, or one of its `templateOnly` edits, removes, and a hunk inside `AGENTS.md`'s template-maintenance section, which the mod holds as its Template origin.
3. `git -C <mod> apply --reject <patch>`. A three-way merge cannot work here: the patch names the template's blobs, which the mod lacks or holds only under the template names. A hunk that does not fit, because the mod changed the same lines, is left in a `.rej` file beside its file: resolve each with the user, the mod's own change kept unless they say otherwise, then delete the `.rej` files.
4. A change the diff cannot carry is applied by hand, where the user wants it:
   - A new optional part in the manifest: offer the part itself, its files and edits as the manifest declares them.
   - A change to `template/init.ts` in what init writes (the README skeleton, `.template.json`, `AGENTS.md`'s Template origin, the mod's fields): write the same in the mod.
5. Verify in the mod: `mise check` and `mise test`, plus `mise build`, the game closed, where the commit touched C# or the build. Where it touched C#, `mise fix:cs` last, right before the commit, as `AGENTS.md` asks.
6. Commit, where the user said to: the template commit's own type and summary, its body naming it (`From Greenfield Mod Template <sha>.`), and `templateCommit` in `.template.json` set to `<sha>` in the same commit.

**Done when** each commit that applies is applied, already held, or skipped, and each applied one verified.

## 4. Close

Set `templateCommit` in `.template.json` to the clone's HEAD, whose commits step 2 listed, skipped and template-only ones included, and commit it where the user said to (`chore: record Greenfield Mod Template <sha>`), so the next update starts after it.

Summarize in bullets: what was applied, what was skipped and why, and what the user chose to apply by hand later.

**Done when** `templateCommit` names the clone's HEAD and the summary is given.

## Where the mod departs from the template

To list what the mod changed in the template's files (a hunk step 3 cannot fit, or the user asks), rebuild the template as `mise init` would have written the mod, in a worktree of the clone, since init deletes `template/` from the folder it runs in: `git -C <template> worktree add <folder> <templateCommit>`, `<folder>` a new temporary folder.
There, run `mise init` with the mod's ID and prefix from `names`, its `--agent-dir`, `--versioning semver` unless the mod's version opens with the year, its `--crowdin-project-id` where it kept Crowdin, a `--no-<part>` for each part `.template.json`'s `parts` marks false (`--formatter dotnet-format` for `jb`), and `--name`, `--author` and `--description` of any value, then `bun install` and `mise fix:oxfmt`.
`diff -rq <folder> <mod>`, `.git`, `node_modules` and build output excluded, lists every template file the mod changed; files only the mod holds are its own.
Delete the worktree's folder along with the clone.
