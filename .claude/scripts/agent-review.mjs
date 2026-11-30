#!/usr/bin/env node
// Posts the reviewer's verdict as the commit status `agent-review` (ADR-030).
// Usage: node .claude/scripts/agent-review.mjs <pr> <full head sha that was reviewed> <success|failure>
// Refuses when the PR is not open or has newer commits than the reviewed one. It can do nothing else.
import { spawnSync } from 'node:child_process';

const REPO = 'baghos85/mytodoapp';
const CONTEXT = 'agent-review';
const DESCRIPTIONS = { success: 'Reviewer: ready to merge', failure: 'Reviewer: changes needed' };

function fail(message) {
  console.error(`agent-review: ${message}`);
  process.exit(1);
}

function gh(args) {
  const result = spawnSync('gh', args, { encoding: 'utf8' });
  if (result.error || result.status !== 0) fail((result.error?.message ?? result.stderr ?? '').trim() || 'gh failed');
  return result.stdout;
}

const [pr, sha, state, ...rest] = process.argv.slice(2);
if (rest.length > 0 || !/^[1-9]\d*$/.test(pr ?? '') || !/^[0-9a-f]{40}$/.test(sha ?? '') || !Object.hasOwn(DESCRIPTIONS, state ?? '')) {
  fail('usage: agent-review.mjs <pr> <40-character head sha> <success|failure>');
}

const { state: prState, headRefOid } = JSON.parse(gh(['pr', 'view', pr, '--repo', REPO, '--json', 'state,headRefOid']));
if (prState !== 'OPEN') fail(`PR #${pr} is ${prState}, not OPEN`);
if (headRefOid !== sha) fail(`PR #${pr} is now at ${headRefOid}, not the reviewed ${sha}: review the new commits first`);

gh([
  'api', '--method', 'POST', `repos/${REPO}/statuses/${sha}`,
  '-f', `state=${state}`, '-f', `context=${CONTEXT}`, '-f', `description=${DESCRIPTIONS[state]}`,
]);
console.log(`agent-review: ${state} posted on PR #${pr} at ${sha}`);
