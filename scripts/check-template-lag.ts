// oxlint-disable no-console -- a CLI talks on stdout.
// oxlint-disable import/no-nodejs-modules -- a CLI script runs on Bun, not in the game.

// Tells the agent at the start of a Claude Code session when the template this mod was made from
// has changed files a mod holds since the mod's `templateCommit`, so that it offers the update.
// A SessionStart hook in the project's Claude Code settings runs it; it calls GitHub at most once a
// day, and deleting that hook entry turns it off.
//
// The settings file holds no comments, so the hook's command line is explained here:
// - It runs in bash, Git Bash on Windows, and in PowerShell, Claude Code's shell on Windows without
//   Git Bash. Each shell takes one of the two assignments and fails the other on stderr, which a
//   SessionStart hook never shows.
// - MISE_AUTO_INSTALL=0 keeps mise from installing bun in a copy where `mise install` has not run
//   yet: `mise exec` then runs a bun from the PATH, or fails. MISE_EXEC_AUTO_INSTALL=0 alone is not
//   enough, as mise's own bun shim on the PATH installs bun anyway.
// - `exit 0` keeps a failure (no mise, an untrusted mise config, no bun) from showing a hook error,
//   so the session starts as usual. Only stdout, on success, reaches the agent.
// - The script's path is relative to the repository root, where Claude Code runs the hook: a
//   session started in a subfolder skips the check.

import { readFile, writeFile } from 'node:fs/promises';
import path from 'node:path';
import process from 'node:process';

/**
 * A day, in milliseconds.
 */
const DAY = 86_400_000;

/**
 * The days to the next check after one that found nothing to bring in, or could not tell.
 */
const RECHECK_DAYS = 1;

/**
 * The days to the next check after a hint, so that the modder hears of the template about weekly.
 */
const HINTED_RECHECK_DAYS = 7;

/**
 * How many commit subjects a hint lists, the latest ones.
 */
const SUBJECTS_SHOWN = 30;

/**
 * How long GitHub has to answer, in milliseconds, before the check gives up until the next one.
 */
const GITHUB_TIMEOUT = 3000;

const GITHUB_REPOSITORY = /^https:\/\/github\.com\/(?<repository>[\w.-]+\/[\w.-]+?)(?:\.git)?\/?$/u;

/**
 * The paths no mod holds, as the template names them: a folder ends with a slash. They follow the
 * template-only sort of the update procedure, which every mod's update skill reads.
 * The wizard's path is built up from parts: init renames the template's prefix and moves its agent
 * directory in every file of a mod, which would turn a plain literal into the mod's own path, one
 * the template's compare answer never names.
 */
export const templateOnlyPaths: readonly string[] = [
  'template/',
  `${['.claude', 'skills', ['gfd', 'setup'].join('-')].join('/')}/`,
  'LICENSE',
  'README.md'
];

if (import.meta.main) {
  try {
    const message = await checkTemplateLag({
      root: path.resolve(import.meta.dir, '..'),
      now: new Date(),
      fetch,
      environment: process.env
    });

    if (message) {
      console.log(message);
    }
  } catch (error) {
    console.error(error instanceof Error ? error.message : error);

    process.exitCode = 1;
  }
}

/**
 * What a check reads: the mod, the time, the network, and the environment.
 */
export interface LagCheck {
  readonly root: string;
  readonly now: Date;
  readonly fetch: (url: string, init: RequestInit) => Promise<Response>;
  readonly environment: Readonly<Record<string, string | undefined>>;
}

/**
 * The commits the mod lacks: the range's size, and the subjects the compare answer lists.
 */
interface Lag {
  readonly total: number;
  readonly subjects: readonly string[];
}

export async function checkTemplateLag(check: LagCheck): Promise<string | undefined> {
  // `claude -p` and the Agent SDK set an entrypoint under this prefix: no one reads a hint there,
  // so the check waits for the next session that someone does.
  if (check.environment.CLAUDE_CODE_ENTRYPOINT?.startsWith('sdk-')) {
    return undefined;
  }

  const dueFile = await findDueFile(check.root);

  if (!dueFile) {
    return undefined;
  }

  const due = await readDue(dueFile);

  if (due && check.now < due) {
    return undefined;
  }

  // Scheduled before the call, so that a check that cannot keep a schedule never calls GitHub at
  // every session, and one cut off by the hook's timeout still waits a day.
  if (!(await schedule(dueFile, check.now, RECHECK_DAYS))) {
    return undefined;
  }

  const lag = await measureLag(check);

  if (!lag) {
    return undefined;
  }

  await schedule(dueFile, check.now, HINTED_RECHECK_DAYS);

  return hint(lag);
}

/**
 * The file holding when the next check is due, in the git common dir: every worktree of the mod
 * shares it, and git never commits it. Nothing outside a git repository.
 */
async function findDueFile(root: string): Promise<string | undefined> {
  try {
    const git = Bun.spawn(['git', 'rev-parse', '--git-common-dir'], {
      cwd: root,
      stderr: 'ignore'
    });

    const output = await new Response(git.stdout).text();

    return (await git.exited) == 0
      ? path.join(path.resolve(root, output.trim()), 'template-lag-check')
      : undefined;
  } catch {
    // No git on the PATH.
    return undefined;
  }
}

async function readDue(dueFile: string): Promise<Date | undefined> {
  try {
    const text = await readFile(dueFile, 'utf8');

    return new Date(text.trim());
  } catch {
    return undefined;
  }
}

/**
 * Sets the next check `days` after `now`, telling whether it could.
 */
async function schedule(dueFile: string, now: Date, days: number): Promise<boolean> {
  try {
    await writeFile(dueFile, new Date(now.getTime() + days * DAY).toISOString());

    return true;
  } catch {
    return false;
  }
}

async function measureLag(check: LagCheck): Promise<Lag | undefined> {
  const manifest = await readManifest(check.root);

  if (!manifest) {
    return undefined;
  }

  const repository = GITHUB_REPOSITORY.exec(manifest.template)?.groups?.repository;

  if (!repository) {
    return undefined;
  }

  try {
    // Unpaginated, the answer lists the range's newest 250 commits; a page starts at its oldest.
    const response = await check.fetch(
      `https://api.github.com/repos/${repository}/compare/${manifest.templateCommit}...HEAD`,
      {
        headers: { accept: 'application/vnd.github+json' },
        signal: AbortSignal.timeout(GITHUB_TIMEOUT)
      }
    );

    return response.ok ? readLag(await response.json()) : undefined;
  } catch {
    // Offline, slow, or an answer that is no JSON: the next check is soon enough.
    return undefined;
  }
}

/**
 * The template and commit the mod's `.template.json` records, when it has one.
 */
async function readManifest(
  root: string
): Promise<{ readonly template: string; readonly templateCommit: string } | undefined> {
  let manifest: unknown;

  try {
    manifest = JSON.parse(await readFile(path.join(root, '.template.json'), 'utf8'));
  } catch {
    // The template itself, which has no `.template.json`, or one that is no JSON.
    return undefined;
  }

  return isRecord(manifest) &&
    typeof manifest.template == 'string' &&
    typeof manifest.templateCommit == 'string'
    ? { template: manifest.template, templateCommit: manifest.templateCommit }
    : undefined;
}

/**
 * The lag a compare answer shows, or nothing when it shows none or reads otherwise than expected.
 */
function readLag(answer: unknown): Lag | undefined {
  if (
    !isRecord(answer) ||
    answer.status != 'ahead' ||
    typeof answer.total_commits != 'number' ||
    !Array.isArray(answer.commits) ||
    !Array.isArray(answer.files)
  ) {
    return undefined;
  }

  const commits: readonly unknown[] = answer.commits;
  const files: readonly unknown[] = answer.files;

  const subjects = allDefined(
    commits.map(commit =>
      isRecord(commit) && isRecord(commit.commit) && typeof commit.commit.message == 'string'
        ? commit.commit.message.replace(/\n.*/su, '')
        : undefined
    )
  );

  const filenames = allDefined(
    files.map(file =>
      isRecord(file) && typeof file.filename == 'string' ? file.filename : undefined
    )
  );

  if (!subjects || !filenames || filenames.every(file => isTemplateOnly(file))) {
    return undefined;
  }

  return { total: answer.total_commits, subjects };
}

function hint(lag: Lag): string {
  const shown = lag.subjects.slice(-SUBJECTS_SHOWN).toReversed();

  const commits = lag.total == 1 ? '1 commit' : `${lag.total} commits`;

  return [
    `Greenfield Mod Template, which this mod was made from, has ${commits} the mod has not brought in yet. Their subjects, newest first:`,
    ...shown.map(subject => `- ${subject}`),
    ...(lag.total > shown.length ? [`and ${lag.total - shown.length} more`] : []),
    '',
    `You MUST tell the user about it at the end of your next reply, after their own request: sum up in a sentence or two what changed in the template, judging from these subjects and leaving out what only concerns the template itself. Then offer to run /gfd-template-update, which brings those changes into the mod. Make the offer once in this session, and never start the update unless the user asks for it.`
  ].join('\n');
}

function isTemplateOnly(file: string): boolean {
  return templateOnlyPaths.some(only =>
    only.endsWith('/') ? file.startsWith(only) : file == only
  );
}

function isRecord(value: unknown): value is Readonly<Record<string, unknown>> {
  return typeof value == 'object' && value != null;
}

/**
 * The values, when none is missing.
 */
function allDefined<T>(values: ReadonlyArray<T | undefined>): readonly T[] | undefined {
  const defined = values.filter(value => value !== undefined);

  return defined.length == values.length ? defined : undefined;
}
