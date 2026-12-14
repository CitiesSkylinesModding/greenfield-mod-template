// oxlint-disable import/no-nodejs-modules -- tests run on Bun, not in the game.
// oxlint-disable no-sync -- the git calls set up a repository the test then reads.

import { afterAll, beforeEach, describe, expect, test } from 'bun:test';
import { mkdir, mkdtemp, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { checkTemplateLag, type LagCheck } from '../scripts/check-template-lag';
import { WIZARD_SKILL } from './manifest';

const DAY = 86_400_000;

const WEEK_IN_DAYS = 7;

const start = new Date('2026-12-14T09:00:00Z');

const TEMPLATE_COMMIT = 'abc1234';

const temporaryRoots: string[] = [];

afterAll(async () => {
  await Promise.allSettled(temporaryRoots.map(root => rm(root, { recursive: true, force: true })));
});

/**
 * A stubbed compare-API call, recording the URLs asked for.
 */
interface StubbedFetch {
  readonly fetch: LagCheck['fetch'];
  readonly urls: string[];
}

function stubFetch(answer: () => Promise<Response>): StubbedFetch {
  const urls: string[] = [];

  return {
    urls,
    fetch: url => {
      urls.push(url);

      return answer();
    }
  };
}

/**
 * A compare-API answer: `subjects` are the commits it lists, oldest first.
 */
function compare(answer: {
  status?: string;
  total?: number;
  subjects?: readonly string[];
  files?: readonly string[];
}): () => Promise<Response> {
  const subjects = answer.subjects ?? ['feat: one shared improvement'];

  const body = {
    status: answer.status ?? 'ahead',
    total_commits: answer.total ?? subjects.length,
    commits: subjects.map(subject => ({ commit: { message: `${subject}\n\nThe body.` } })),
    files: (answer.files ?? ['scripts/environment.ts']).map(filename => ({ filename }))
  };

  return () => Promise.resolve(Response.json(body));
}

function git(cwd: string, ...args: string[]): void {
  const result = Bun.spawnSync(
    [
      'git',
      '-c',
      'user.name=Test',
      '-c',
      'user.email=test@localhost',
      '-c',
      'commit.gpgsign=false',
      ...args
    ],
    { cwd, stderr: 'pipe' }
  );

  if (!result.success) {
    throw new Error(`git ${args.join(' ')}: ${result.stderr.toString()}`);
  }
}

/**
 * A temporary git repository holding a `.template.json`, or none with `templateJson` null.
 */
async function modRepository(templateJson: object | null = {}): Promise<string> {
  const root = await temporaryFolder();

  git(root, 'init', '--quiet');

  if (templateJson) {
    await writeTemplateJson(root, templateJson);
  }

  return root;
}

async function temporaryFolder(): Promise<string> {
  const folder = await mkdtemp(path.join(tmpdir(), 'check-template-lag-'));

  temporaryRoots.push(folder);

  return folder;
}

/**
 * Writes a `.template.json` naming a template on GitHub, with `fields` over it.
 */
async function writeTemplateJson(root: string, fields: object): Promise<void> {
  await writeFile(
    path.join(root, '.template.json'),
    JSON.stringify({
      template: 'https://github.com/CitiesSkylinesModding/some-template',
      templateCommit: TEMPLATE_COMMIT,
      ...fields
    })
  );
}

/**
 * Whether a check at `time` calls GitHub, its answer the given one.
 */
async function callsAt(
  root: string,
  time: number,
  answer: () => Promise<Response> = compare({})
): Promise<boolean> {
  const { fetch, urls } = stubFetch(answer);

  await checkTemplateLag({ root, now: new Date(time), fetch, environment: {} });

  return urls.length > 0;
}

/**
 * Expects the next check `days` after `start`, the first check having run then.
 */
async function expectNextCheckIn(root: string, days: number): Promise<void> {
  expect(await callsAt(root, start.getTime() + days * DAY - 1)).toBe(false);
  expect(await callsAt(root, start.getTime() + days * DAY)).toBe(true);
}

describe('checkTemplateLag', () => {
  let root: string;

  beforeEach(async () => {
    root = await modRepository();
  });

  test(`hints when the template changed shared files since the mod`, async () => {
    const { fetch, urls } = stubFetch(
      compare({ subjects: ['feat: a shared improvement', 'fix: a shared fix'] })
    );

    const hint = await checkTemplateLag({ root, now: start, fetch, environment: {} });

    expect(urls).toEqual([
      `https://api.github.com/repos/CitiesSkylinesModding/some-template/compare/${TEMPLATE_COMMIT}...HEAD`
    ]);

    expect(hint).toContain('2 commits');
    expect(hint).toContain('- fix: a shared fix\n- feat: a shared improvement\n');

    await expectNextCheckIn(root, WEEK_IN_DAYS);
  });

  test(`stays silent when the template has nothing since the mod, checking again in a day`, async () => {
    const { fetch } = stubFetch(compare({ status: 'identical', subjects: [], files: [] }));

    expect(await checkTemplateLag({ root, now: start, fetch, environment: {} })).toBeUndefined();

    await expectNextCheckIn(root, 1);
  });

  test(`stays silent when the template changed only what never reaches a mod`, async () => {
    const { fetch } = stubFetch(
      compare({
        files: ['template/update.md', `${WIZARD_SKILL}/SKILL.md`, 'LICENSE', 'README.md']
      })
    );

    expect(await checkTemplateLag({ root, now: start, fetch, environment: {} })).toBeUndefined();

    await expectNextCheckIn(root, 1);
  });

  test(`hints on a shared file beside a template-only one`, async () => {
    const { fetch } = stubFetch(
      compare({ files: ['template/update.md', `${WIZARD_SKILL}-notes/SKILL.md`, 'docs/README.md'] })
    );

    expect(await checkTemplateLag({ root, now: start, fetch, environment: {} })).toBeDefined();
  });

  test(`lists the 30 latest subjects, newest first, and counts the rest`, async () => {
    const subjects = Array.from({ length: 31 }, (_, i) => `feat: change ${i + 1}`);

    const { fetch } = stubFetch(compare({ subjects }));

    const hint = await checkTemplateLag({ root, now: start, fetch, environment: {} });

    expect(hint).toContain('has 31 commits');
    expect(hint).toContain('- feat: change 31\n- feat: change 30\n');
    expect(hint).toContain('- feat: change 2\nand 1 more\n');
    expect(hint).not.toContain('- feat: change 1\n');
  });

  test(`lists the newest subjects and counts the rest when GitHub lists only part of the range`, async () => {
    const subjects = Array.from({ length: 250 }, (_, i) => `feat: change ${i + 1}`);

    const { fetch } = stubFetch(compare({ total: 300, subjects }));

    const hint = await checkTemplateLag({ root, now: start, fetch, environment: {} });

    expect(hint).toContain('has 300 commits');
    expect(hint).toContain('Their subjects, newest first:');
    expect(hint).toContain('- feat: change 250\n');
    expect(hint).toContain('and 270 more\n');
  });

  test(`tells the agent it MUST tell the user, then offer the update skill without starting it`, async () => {
    const { fetch } = stubFetch(compare({}));

    const hint = await checkTemplateLag({ root, now: start, fetch, environment: {} });

    expect(hint).toContain('has 1 commit ');
    expect(hint).toContain('You MUST tell the user');
    expect(hint).toContain('at the end of your next reply');
    expect(hint).toContain('offer to run /gfd-template-update');
    expect(hint).toContain('never start the update unless the user asks');
  });

  test.each([
    ['no .template.json', null, compare({})],
    [
      'a template not on GitHub',
      { template: 'https://gitlab.com/someone/some-template' },
      compare({})
    ],
    ['a fetch that throws', {}, () => Promise.reject(new TypeError(`Unable to connect.`))],
    [
      'a rate limit',
      {},
      () => Promise.resolve(Response.json({ message: 'API rate limit exceeded' }, { status: 403 }))
    ],
    [
      'an unknown commit',
      {},
      () => Promise.resolve(Response.json({ message: 'Not Found' }, { status: 404 }))
    ],
    ['a diverged history', {}, compare({ status: 'diverged' })],
    ['an answer that is no JSON', {}, () => Promise.resolve(new Response('<html></html>'))],
    ['an answer of another shape', {}, () => Promise.resolve(Response.json({ status: 'ahead' }))]
  ])(`stays silent on %s, checking again in a day`, async (_, templateJson, answer) => {
    const mod = await modRepository(templateJson);

    const { fetch } = stubFetch(answer);

    expect(
      await checkTemplateLag({ root: mod, now: start, fetch, environment: {} })
    ).toBeUndefined();

    await writeTemplateJson(mod, {});
    await expectNextCheckIn(mod, 1);
  });

  test(`gives up on a GitHub that does not answer in time`, async () => {
    const fetch: LagCheck['fetch'] = (_, init) =>
      // oxlint-disable-next-line promise/avoid-new -- the stub answers only by its abort signal.
      new Promise((_resolve, reject) => {
        init.signal?.addEventListener('abort', () => {
          reject(new Error(`The operation timed out.`));
        });
      });

    expect(await checkTemplateLag({ root, now: start, fetch, environment: {} })).toBeUndefined();

    await expectNextCheckIn(root, 1);
  });

  test(`stays silent outside a git repository, never calling GitHub`, async () => {
    const copy = await temporaryFolder();

    await writeTemplateJson(copy, {});

    const { fetch, urls } = stubFetch(compare({}));

    expect(
      await checkTemplateLag({ root: copy, now: start, fetch, environment: {} })
    ).toBeUndefined();
    expect(urls).toEqual([]);
  });

  test(`stays silent where it cannot keep its schedule, never calling GitHub`, async () => {
    await mkdir(path.join(root, '.git', 'template-lag-check'));

    const { fetch, urls } = stubFetch(compare({}));

    expect(await checkTemplateLag({ root, now: start, fetch, environment: {} })).toBeUndefined();
    expect(urls).toEqual([]);
  });

  test.each(['sdk-cli', 'sdk-ts', 'sdk-py'])(
    `leaves the check to the next session someone reads under the %s entrypoint`,
    async entrypoint => {
      const { fetch, urls } = stubFetch(compare({}));

      const environment = { CLAUDE_CODE_ENTRYPOINT: entrypoint };

      expect(await checkTemplateLag({ root, now: start, fetch, environment })).toBeUndefined();
      expect(urls).toEqual([]);

      expect(await callsAt(root, start.getTime())).toBe(true);
    }
  );

  test(`checks in an interactive session`, async () => {
    const { fetch } = stubFetch(compare({}));

    const environment = { CLAUDE_CODE_ENTRYPOINT: 'cli' };

    expect(await checkTemplateLag({ root, now: start, fetch, environment })).toBeDefined();
  });

  test(`keeps one schedule across the worktrees of a mod`, async () => {
    git(root, 'commit', '--quiet', '--allow-empty', '-m', 'chore: the mod');

    const worktree = path.join(await temporaryFolder(), 'worktree');

    git(root, 'worktree', 'add', '--quiet', worktree);
    await writeTemplateJson(worktree, {});

    expect(await callsAt(root, start.getTime())).toBe(true);
    expect(await callsAt(worktree, start.getTime() + WEEK_IN_DAYS * DAY - 1)).toBe(false);
    expect(await callsAt(worktree, start.getTime() + WEEK_IN_DAYS * DAY)).toBe(true);
    expect(await callsAt(root, start.getTime() + WEEK_IN_DAYS * DAY + 1)).toBe(false);
  });
});
