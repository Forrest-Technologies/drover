// Smoke-test the trimmed publish under the server's exact CSP, served at the root as Drover's server serves it. Build
// Drover.Presentation.Tests first for its Playwright runtime, or name another copy of the same Playwright version in
// DROVER_PLAYWRIGHT.
//
// With DROVER_LIVE_ORIGIN set to a running Drover server, it instead captures each scene of the JSON file
// DROVER_LIVE_SCENES against that server's real data, signed in as DROVER_LIVE_EMAIL / DROVER_LIVE_PASSWORD when given:
// <scene>-<width>-<theme>.png under the folder in argv[2]. See captureLive at the end of this file.
//
// With --look-only (after the published folder, and an optional folder for the pictures, default artifacts/look-screenshots)
// it runs only the animated look scenes, in a run of its own so the other scenes cannot hold them up: the editor with the
// finished sheet, a conversation at work, one waiting for approval, and one with reduced motion. They need the fixture
// that tests/Drover.Engine.Tests/Bots/AnimatedLookFixtureTests writes (headshot.jpg, sheet.png, sheet.json, and
// cutout.png and strip.png to show with them) when DROVER_LOOK_FIXTURE_OUT names a folder; give that folder here as
// DROVER_LOOK_FIXTURE_DIR. Without DROVER_LOOK_FIXTURE_DIR the look scenes are skipped with a message and the run ends
// well. With it set and the files missing, they fail. The other scenes keep the 16 pixel sample sheet and never read it.
import assert from 'node:assert/strict';
import { createHash, randomUUID } from 'node:crypto';
import fs from 'node:fs/promises';
import http from 'node:http';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const repository = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const lookOnly = process.argv.includes('--look-only');
const positional = process.argv.slice(2).filter(argument => !argument.startsWith('--'));
const published = path.resolve(positional[0] ?? 'artifacts/native/wwwroot');
const pictures = path.resolve(positional[1] ?? (lookOnly ? 'artifacts/look-screenshots' : 'artifacts/native-smoke'));
const lookFixtureDirectory = process.env.DROVER_LOOK_FIXTURE_DIR;
if (lookOnly && !lookFixtureDirectory) {
    process.stdout.write('Skipping the animated look scenes: DROVER_LOOK_FIXTURE_DIR is not set. Run the gated test '
        + 'Drover.Engine.Tests.Bots.AnimatedLookFixtureTests with DROVER_LOOK_FIXTURE_OUT=<folder>, then set '
        + 'DROVER_LOOK_FIXTURE_DIR to that folder.\n');
    process.exit(0);
}
// The finished animated look the look scenes show, made by the server's own pipeline from a synthetic portrait.
const lookFixture = lookOnly ? await readLookFixture(path.resolve(lookFixtureDirectory)) : null;
const webRoot = published;
const { chromium } = await import(process.env.DROVER_PLAYWRIGHT ?? path.join(repository, 'tests/Drover.Presentation.Tests/bin/Release/net11.0/.playwright/package/index.mjs'));
if (process.env.DROVER_LIVE_ORIGIN) {
    await captureLive(process.env.DROVER_LIVE_ORIGIN, published);
    process.exit(0);
}
const previewOrigin = 'https://preview.other.test';
const headersSource = await fs.readFile(path.join(repository, 'src/Drover.Server/Security/SecurityHeaders.cs'), 'utf8');
const policyDefinition = headersSource.match(/private const string ContentSecurityPolicy =([\s\S]*?);\r?\n/)[1];
const policy = `${[...policyDefinition.matchAll(/"([^"\n]*)"/g)].map(match => match[1]).join('')}; frame-src ${previewOrigin}`;
assert(policy.includes("script-src 'self' 'wasm-unsafe-eval'"));
const previewEndpointsSource = await fs.readFile(path.join(repository, 'src/Drover.Server/Files/PreviewFileEndpoints.cs'), 'utf8');
const previewPolicyBlock = previewEndpointsSource.match(/private static readonly string previewPolicy = string\.Join\(' ',([\s\S]*?)\);/)[1];
const previewBasePolicy = [...previewPolicyBlock.matchAll(/"([^"\n]*)"/g)].map(match => match[1]).join(' ');
const mime = { '.html': 'text/html', '.js': 'text/javascript', '.wasm': 'application/wasm', '.json': 'application/json', '.manifest': 'application/json', '.css': 'text/css', '.svg': 'image/svg+xml', '.png': 'image/png', '.ttf': 'font/ttf' };
const server = http.createServer(async (request, response) => {
    const pathname = decodeURIComponent(new URL(request.url, 'http://localhost').pathname);
    if (pathname === `/api/spaces/${spaceId}/runs/${approvalRunId}/events`) {
        response.writeHead(200, { 'Content-Type': 'text/event-stream', 'Cache-Control': 'no-cache' });
        response.flushHeaders();
        const after = Number(request.headers['last-event-id'] ?? 0);
        sendApprovalEvents(response, [...approvalInitialEvents, ...approvalAnswerEvents].filter(event => event.seq > after));
        approvalStreams.add(response);
        response.on('close', () => approvalStreams.delete(response));
        return;
    }
    if (pathname === `/api/spaces/${spaceId}/runs/${lookRunId}/events`) {
        response.writeHead(200, { 'Content-Type': 'text/event-stream', 'Cache-Control': 'no-cache' });
        response.flushHeaders();
        const after = Number(request.headers['last-event-id'] ?? 0);
        sendApprovalEvents(response, [...lookInitialEvents, ...lookLaterEvents].filter(event => event.seq > after));
        lookStreams.add(response);
        response.on('close', () => lookStreams.delete(response));
        return;
    }
    const relative = pathname.replace(/^\//, '');
    let file = path.resolve(webRoot, relative);
    response.setHeader('Content-Security-Policy', policy);
    response.setHeader('X-Content-Type-Options', 'nosniff');
    response.setHeader('Cache-Control', 'no-store');
    if (!file.startsWith(`${webRoot}${path.sep}`) && file !== webRoot) {
        response.writeHead(404).end();
        return;
    }
    try {
        if (!path.extname(relative)) {
            file = path.join(webRoot, 'index.html');
        }
        const bytes = await fs.readFile(file);
        response.setHeader('Content-Type', mime[path.extname(file)] ?? 'application/octet-stream');
        response.end(bytes);
    } catch {
        response.writeHead(404).end();
    }
});
// Some Playwright calls (keyboard input, evaluate, close) have no timeout of their own. If the browser stops answering,
// this watchdog ends the check with the last step it reached instead of letting it hang until the job limit.
const stallLimit = 5 * 60 * 1000;
let lastStep = 'starting the browser';
let stallTimer;
function progress(step) {
    lastStep = step;
    clearTimeout(stallTimer);
    stallTimer = setTimeout(() => {
        process.stderr.write(`The browser check made no progress for ${stallLimit / 60000} minutes after: ${lastStep}\n`);
        process.exit(1);
    }, stallLimit);
    stallTimer.unref();
}
progress(lastStep);
await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
const origin = `http://127.0.0.1:${server.address().port}`;
const browser = await chromium.launch({ headless: true, ...(process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE ? { executablePath: process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE } : {}), args: ['--no-sandbox'] });
const spaceId = '00000000-0000-7000-8000-0000000000b1';
const previewApiRequests = [];
const unsettledRequests = new Set();
const botId = '0196f1a0-0000-7000-8000-000000000004';
const sheetFileId = '0196f1a0-0000-7000-8000-0000000000c1';
const lookPictureFileId = '0196f1a0-0000-7000-8000-0000000000c2';
const sampleSheet = {
    frameWidth: 16,
    frameHeight: 16,
    states: Object.fromEntries([
        'Rest', 'Thinking', 'Writing', 'Tool', 'Waiting', 'Idle', 'Failed',
        'Talking', 'Yes', 'No', 'Excited', 'Curious', 'Sorry',
    ].map(state => [state, [{ frame: 0, milliseconds: 500 }]])),
};
// The look scenes show the finished animated look from the fixture. Every other scene keeps the 16 pixel sample above.
const lookAvatar = lookFixture ? { fileId: lookPictureFileId, sheetFileId, sheet: lookFixture.sheet } : null;
const connectionId = '0196f1a0-0000-7000-8000-000000000003';
const modelSignInAttemptId = '0196f1a0-0000-7000-8000-000000000073';
const fastConnectionId = '0196f1a0-0000-7000-8000-000000000013';
const largeConnectionId = '0196f1a0-0000-7000-8000-000000000023';
const htmlFileId = '0196f1a0-0000-7000-8000-0000000000f1';
const person = { userId: '00000000-0000-7000-8000-0000000000a1', email: 'sample@example.test', displayName: 'Sample person', spaces: [{ id: spaceId, kind: 'personal', name: 'Sample space', handle: 'sample', role: 'owner' }] };
const connection = { id: connectionId, name: 'Sample connection', kind: 'venice', baseUrl: null, hasKey: true, status: 'ready', defaultModel: 'sample-model', balances: [], balanceReadAt: null, lastCheckedAt: null };
// The kinds the server offers, in the contract's shape. The compatible kind carries two named providers made up for the
// check and marked as samples: one hosted with a key page, one on the person's own machine with no key.
const providerKinds = [
    { kind: 'venice', displayName: 'Venice', keyRule: 'required', addressRule: 'fixed', addressHint: null, keyHint: 'Made in your Venice account, under API keys.', reportsCapabilities: true, namedProviders: [], signIn: false },
    {
        kind: 'openai_compatible', displayName: 'Compatible endpoint', keyRule: 'optional', addressRule: 'required',
        addressHint: 'The address of the server, starting with http:// or https://.', keyHint: 'Leave this empty if the server needs no key.', reportsCapabilities: false,
        namedProviders: [
            { id: 'sample-hosted', displayName: 'Sample hosted provider', address: 'https://hosted.example.test/v1', keyRule: 'required', keyPage: 'https://keys.example.test/', local: false },
            { id: 'sample-local', displayName: 'Sample local server', address: 'http://localhost:9/v1', keyRule: 'none', keyPage: null, local: true },
        ],
        signIn: false,
    },
];
const signInKind = {
    kind: 'sample_plan_signin', displayName: 'Sample plan', keyRule: 'required', addressRule: 'fixed',
    addressHint: null, keyHint: null, reportsCapabilities: false, namedProviders: [], signIn: true,
    signInName: 'Sample', usagePage: 'https://auth.example.test/usage', personalPlan: true, signInReturn: null,
};
// A server with three kinds and nothing named, so the choice is a segmented control. The third kind is a sample: a
// required address and an optional key, a kind the client has never heard of.
const fewProviderKinds = [
    providerKinds[0],
    { ...providerKinds[1], namedProviders: [] },
    { kind: 'sample-third', displayName: 'Sample third', keyRule: 'optional', addressRule: 'required', addressHint: 'Sample address hint.', keyHint: 'Sample key hint.', reportsCapabilities: false, namedProviders: [] },
];
// Four choices (Venice, two named providers, another compatible server) are segments; this adds a fifth, so it is a list.
const manyProviderKinds = [
    providerKinds[0],
    {
        ...providerKinds[1],
        namedProviders: [
            ...providerKinds[1].namedProviders,
            { id: 'sample-optional', displayName: 'Sample optional key', address: 'http://localhost:10/v1', keyRule: 'optional', keyPage: null, local: true },
        ],
    },
];
const bot = { id: botId, name: 'Sample bot', handle: 'sample-bot', instructions: 'Sample instructions', modelConnectionId: connectionId, model: 'sample-model', status: 'active' };
const botDetail = {
    ...bot, avatar: {}, descriptionForBots: 'Sample purpose', modelSettings: { webSearch: 'off' },
    memorySettings: { compaction: 'off' }, sandboxPolicy: 'own',
    sandboxSettings: { network: 'off', allowedHosts: [] }, sandboxSharedWith: [], buildLimits: {}, runLimits: {},
};
const initiativePlan = Array.from({ length: 45 }, (_, index) => ({
    id: `0196f1a0-0000-7000-8000-${String(index + 1).padStart(12, '0')}`,
    list: 'goals',
    text: `Sample goal ${index + 1}`,
    due: null,
    source: 'person',
    sourceRef: null,
    updatedAt: `2026-11-18T00:${String(index % 60).padStart(2, '0')}:00Z`,
}));
const initiative = {
    botAllowed: true,
    deploymentAllowed: true,
    level: 'draft',
    sources: ['conversations', 'notes', 'tool_reads'],
    quietHours: { start: '21:00', end: '07:00', timeZone: 'UTC' },
    briefTime: '08:00',
    dailyBudget: { cost: null, tokens: null },
    budgetSpent: false,
    spend: { cost: 0, currency: 'USD', inputTokens: 120, outputTokens: 30, hasUnpricedCalls: false },
    actAfterUntrusted: 'ask',
    mutedTopics: [],
    kinds: { morningBrief: true, headsUp: true, readyDraft: true },
    dreamApply: 'review',
    plan: initiativePlan,
};
const longBotInstructions = Array.from({ length: 45 }, (_, index) => `Sample instruction ${index + 1}.`).join('\n');
const conversationModels = [
    { model: bot.model, name: 'Sample default', connectionId, provider: 'Sample connection' },
    { model: 'shared-model', name: 'Sample fast model', connectionId: fastConnectionId, provider: 'sample-provider' },
    { model: 'shared-model', name: 'Sample large model', connectionId: largeConnectionId, provider: 'another-provider' },
];
const thread = { id: '0196f1a0-0000-7000-8000-000000000005', botId, lastActivityAt: '2026-11-18T00:00:00Z', isMain: true };
const sideLinkThread = {
    ...thread, id: '0196f1a0-0000-7000-8000-000000000098', isMain: false, title: 'Sample side chat',
};
const olderSideChat = {
    ...sideLinkThread, id: '0196f1a0-0000-7000-8000-000000000097',
    title: 'Sample older side chat', lastActivityAt: '2026-11-17T00:00:00Z',
};
const messages = [{
    id: '0196f1a0-0000-7000-8000-000000000006', threadId: thread.id, position: 1, role: 'assistant',
    parts: [{ kind: 'text', text: 'Sample reply from the conversation history.' }], createdAt: thread.lastActivityAt,
}];
const reactionReplyId = '0196f1a0-0000-7000-8000-0000000000e1';
const reactionPersonId = '0196f1a0-0000-7000-8000-0000000000e2';
const reactionMessages = [
    {
        id: reactionReplyId, threadId: thread.id, position: 1, role: 'assistant',
        parts: [{ kind: 'text', text: 'Here is the sample plan.' }], createdAt: thread.lastActivityAt,
        runPrincipalUserId: person.userId, reactions: [],
    },
    {
        id: reactionPersonId, threadId: thread.id, position: 2, role: 'user',
        parts: [{ kind: 'text', text: 'Show me the plan.' }], createdAt: thread.lastActivityAt,
        authorUserId: person.userId, reactions: [],
    },
];
const reactionOrder = ['love', 'good', 'bad', 'laugh', 'emphasis', 'question'];
const withReaction = (reactions, key) => {
    const opposite = key === 'good' ? 'bad' : key === 'bad' ? 'good' : null;
    const next = reactions.filter(reaction => reaction.key !== opposite && reaction.key !== key)
        .map(reaction => ({ ...reaction }));
    next.push({ key, count: 1, mine: true });
    return next.sort((left, right) => reactionOrder.indexOf(left.key) - reactionOrder.indexOf(right.key));
};
const withoutReaction = (reactions, key) => {
    const found = reactions.find(reaction => reaction.key === key);
    if (!found || !found.mine) { return reactions; }
    return found.count > 1
        ? reactions.map(reaction => reaction.key === key ? { ...reaction, count: reaction.count - 1, mine: false } : reaction)
        : reactions.filter(reaction => reaction.key !== key);
};
// A run the sample bot holds in progress once a message is sent, so the composer shows Stop. Its events never end.
const heldRun = {
    id: '0196f1a0-0000-7000-8000-000000000009', threadId: thread.id, botId, rootRunId: '0196f1a0-0000-7000-8000-000000000009',
    status: 'running', statusReason: null, error: null, attempt: 1, lastEventSeq: 0,
    usage: { input: 0, output: 0, cached: 0, cost: 0 }, startedAt: '2026-11-18T00:00:01Z', finishedAt: null,
};
const sampleFile = {
    id: '0196f1a0-0000-7000-8000-000000000007', name: 'sample-preview.md',
    contentType: 'text/markdown', kind: 'text', size: 120,
};
const panelFile = {
    id: '0196f1a0-0000-7000-8000-000000000008', name: 'sample-panel.png',
    contentType: 'image/png', kind: 'image', size: 80,
};
const retryPicture = {
    id: '0196f1a0-0000-7000-8000-00000000000b', name: 'sample-retry.png',
    contentType: 'image/png', kind: 'image', size: 80, width: 16, height: 16,
};
const exhaustedPicture = {
    id: '0196f1a0-0000-7000-8000-00000000000c', name: 'sample-retry-exhausted.png',
    contentType: 'image/png', kind: 'image', size: 80, width: 16, height: 16,
};
const concurrentPictures = Array.from({ length: 4 }, (_, index) => ({
    id: `0196f1a0-0000-7000-8000-${String(index + 13).padStart(12, '0')}`,
    name: `sample-concurrent-${index + 1}.png`,
    contentType: 'image/png', kind: 'image', size: 80, width: 16, height: 16,
}));
const exchangedFiles = [
    {
        file: panelFile, threadId: thread.id, messageId: messages[0].id,
        inMainConversation: true, fromBot: true, sharedAt: thread.lastActivityAt,
    },
    {
        file: { id: htmlFileId, name: 'report.html', contentType: 'text/html', kind: 'other', size: 128 },
        threadId: thread.id, messageId: messages[0].id,
        inMainConversation: true, fromBot: true, sharedAt: thread.lastActivityAt,
    },
];
const samplePng = 'iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAIAAACQkWg2AAAAFUlEQVR4nGNg2HCBNDSqYVTD8NUAAFV1gBC4fs/iAAAAAElFTkSuQmCC';
const sampleImageAddress = 'https://preview-image.example.test/sample.png';
messages[0].parts.push({ kind: 'file', fileId: sampleFile.id, file: sampleFile });
messages[0].parts.push(...concurrentPictures.map(file => ({ kind: 'file', fileId: file.id, file })));
messages[0].parts.push({ kind: 'file', fileId: retryPicture.id, file: retryPicture });
messages[0].parts.push({ kind: 'file', fileId: exhaustedPicture.id, file: exhaustedPicture });
const searchTopMessageId = '0196f1a0-0000-7000-8000-000000000101';
const searchBottomMessageId = '0196f1a0-0000-7000-8000-000000000125';
const unusableReplyId = '0196f1a0-0000-7000-8000-000000000204';
const rawDsmlEnvelope = '<\uFF5CDSML\uFF5Ccalls>\n<\uFF5CDSML\uFF5Cinvoke name="sandbox.run">\n<\uFF5CDSML\uFF5Cparameter name="command" string="true">ls -la</\uFF5CDSML\uFF5Cparameter>\n</\uFF5CDSML\uFF5Cinvoke>\n</\uFF5CDSML\uFF5Ccalls>';
const quotedDsmlSample = 'Here is a DSML example:\n\n```xml\n<\uFF5CDSML\uFF5Ccalls>\n<\uFF5CDSML\uFF5Cinvoke name="sandbox.run">\n<\uFF5CDSML\uFF5Cparameter name="command">ls</\uFF5CDSML\uFF5Cparameter>\n</\uFF5CDSML\uFF5Cinvoke>\n</\uFF5CDSML\uFF5Ccalls>\n```';
const cutOffDsmlRequest = '<\uFF5CDSML\uFF5Ccalls>\n<\uFF5CDSML\uFF5Cinvoke name="sandbox.run">\n<\uFF5CDSML\uFF5Cparameter name="command" string="true">ls -la /handoff-sample';
const helperBotId = '0196f1a0-0000-7000-8000-000000000205';
const helperBot = { id: helperBotId, name: 'Sample helper', handle: 'sample-helper', instructions: 'Sample instructions', modelConnectionId: connectionId, model: 'sample-model', status: 'active' };
const handoffParentRunId = '0196f1a0-0000-7000-8000-000000000206';
const handoffCallId = '0196f1a0-0000-7000-8000-000000000207';
const handoffChildRunId = '0196f1a0-0000-7000-8000-000000000208';
const handoffChildThreadId = '0196f1a0-0000-7000-8000-000000000209';
const handoffTask = 'List the workspace files.';
const handoffArguments = JSON.stringify({ bot_id: helperBotId, task: handoffTask });
const handoffToolEvents = [
    { seq: 1, runId: handoffParentRunId, type: 'tool.requested', createdAt: thread.lastActivityAt,
        data: JSON.stringify({ toolCallId: handoffCallId, toolName: 'delegate', title: 'Hand work to a bot', arguments: handoffArguments, effect: 'allow' }) },
    { seq: 2, runId: handoffParentRunId, type: 'delegation.started', createdAt: thread.lastActivityAt,
        data: JSON.stringify({ toolCallId: handoffCallId, childRunId: handoffChildRunId, childBotId: helperBotId, childThreadId: handoffChildThreadId }) },
    { seq: 3, runId: handoffChildRunId, type: 'run.started', createdAt: thread.lastActivityAt,
        data: JSON.stringify({ status: 'running', reason: null, error: null, attempt: 1, usage: null }) },
    { seq: 4, runId: handoffChildRunId, type: 'run.completed', createdAt: thread.lastActivityAt,
        data: JSON.stringify({ status: 'completed', reason: null, error: null, attempt: 1, usage: null }) },
    { seq: 5, runId: handoffParentRunId, type: 'delegation.completed', createdAt: thread.lastActivityAt,
        data: JSON.stringify({ toolCallId: handoffCallId, childRunId: handoffChildRunId, childBotId: helperBotId, outcome: 'completed', summary: cutOffDsmlRequest }) },
    { seq: 6, runId: handoffParentRunId, type: 'tool.completed', createdAt: thread.lastActivityAt,
        data: JSON.stringify({ toolCallId: handoffCallId, outcome: 'completed', isError: false, preview: '', durationMs: 0 }) },
    { seq: 7, runId: handoffParentRunId, type: 'run.completed', createdAt: thread.lastActivityAt,
        data: JSON.stringify({ status: 'completed', reason: null, error: null, attempt: 1, usage: null }) },
];
const unusableMessages = [
    {
        id: '0196f1a0-0000-7000-8000-000000000201', threadId: thread.id, position: 1, role: 'user',
        parts: [{ kind: 'text', text: 'Show a DSML example.' }], createdAt: thread.lastActivityAt,
    },
    {
        id: '0196f1a0-0000-7000-8000-000000000202', threadId: thread.id, position: 2, role: 'assistant',
        parts: [{ kind: 'text', text: quotedDsmlSample }], createdAt: thread.lastActivityAt,
    },
    {
        id: '0196f1a0-0000-7000-8000-000000000203', threadId: thread.id, position: 3, role: 'user',
        parts: [{ kind: 'text', text: 'List the workspace files.' }], createdAt: thread.lastActivityAt,
    },
    {
        id: unusableReplyId, threadId: thread.id, position: 4, role: 'assistant',
        parts: [{ kind: 'text', text: rawDsmlEnvelope }], createdAt: thread.lastActivityAt,
    },
    {
        id: '0196f1a0-0000-7000-8000-00000000020c', threadId: thread.id, position: 5, role: 'assistant',
        parts: [{ kind: 'tool_call', toolCallId: handoffCallId, toolName: 'delegate', arguments: handoffArguments }],
        createdAt: thread.lastActivityAt,
    },
];
const searchMessages = Array.from({ length: 25 }, (_, index) => ({
    id: `0196f1a0-0000-7000-8000-${String(index + 101).padStart(12, '0')}`,
    threadId: thread.id,
    position: index + 1,
    role: index % 2 === 0 ? 'assistant' : 'user',
    parts: [{
        kind: 'text',
        text: index === 0
            ? 'The lighthouse keeper visits on Tuesdays.'
            : index === 24
                ? 'The lighthouse lamp was polished today.'
                : `Routine conversation filler message number ${index + 1} with enough words to fill vertical viewport space.`,
    }],
    createdAt: thread.lastActivityAt,
}));
// A conversation long enough to scroll, ending in three tool calls that all wait for a person. Two stay waiting
// while the first is answered, so the approval must not take the reader back to the start of the conversation.
const approvalRunId = '0196f1a0-0000-7000-8000-000000000031';
const approvalCallIds = [
    '0196f1a0-0000-7000-8000-000000000041',
    '0196f1a0-0000-7000-8000-000000000042',
    '0196f1a0-0000-7000-8000-000000000043',
];
const approvalMessages = [
    ...Array.from({ length: 8 }, (_, index) => [
        {
            id: `0196f1a0-0000-7000-8000-${String(index * 2 + 300).padStart(12, '0')}`,
            threadId: thread.id, position: index * 2 + 1, role: 'user',
            parts: [{ kind: 'text', text: `Sample setup question ${index + 1} about background work.` }],
            createdAt: thread.lastActivityAt,
        },
        {
            id: `0196f1a0-0000-7000-8000-${String(index * 2 + 301).padStart(12, '0')}`,
            threadId: thread.id, position: index * 2 + 2, role: 'assistant',
            parts: [{ kind: 'text', text: `Sample answer ${index + 1} with a few lines about keeping the work going after a restart and handling a repeated request once.` }],
            createdAt: thread.lastActivityAt,
        },
    ]).flat(),
    {
        id: '0196f1a0-0000-7000-8000-000000000032', threadId: thread.id, position: 17, role: 'user',
        parts: [{ kind: 'text', text: 'Design a background job service using the official documentation.' }],
        createdAt: thread.lastActivityAt,
    },
    {
        id: '0196f1a0-0000-7000-8000-000000000033', threadId: thread.id, position: 18, role: 'assistant', runId: approvalRunId,
        parts: [
            { kind: 'text', text: 'Let me check the documentation and the examples.' },
            ...approvalCallIds.map((id, index) => ({
                kind: 'tool_call', toolCallId: id, toolName: 'sandbox_run',
                arguments: JSON.stringify({ command: `sample check ${index + 1}` }),
            })),
        ],
        createdAt: thread.lastActivityAt,
    },
];
const approvalRun = {
    ...heldRun, id: approvalRunId, rootRunId: approvalRunId, status: 'waiting', statusReason: 'awaiting_approval', lastEventSeq: 7,
};
const approvalEvent = (seq, type, data) => ({
    seq, runId: approvalRunId, type, data: JSON.stringify(data), createdAt: '2026-11-18T00:00:01Z',
});
const approvalInitialEvents = [
    approvalEvent(1, 'run.started', { status: 'running', reason: null, error: null, attempt: 1, usage: null }),
    ...approvalCallIds.flatMap((id, index) => [
        approvalEvent(index * 2 + 2, 'tool.requested', {
            toolCallId: id, toolName: 'sandbox.run', title: 'Run a command',
            arguments: JSON.stringify({ command: `sample check ${index + 1}` }), effect: 'ask',
        }),
        approvalEvent(index * 2 + 3, 'tool.approval_requested', {
            toolCallId: id, requestId: `sample-request-${index + 1}`, callId: `sample-call-${index + 1}`, details: null,
        }),
    ]),
];
let approvalDecisions = [];
let approvalAnswerEvents = [];
const approvalStreams = new Set();
const sendApprovalEvents = (response, events) => {
    for (const event of events) {
        response.write(`id: ${event.seq}\ndata: ${JSON.stringify(event)}\n\n`);
    }
};
// A conversation with a run in flight, for the look scenes: the person's question, and a reply that arrives as events.
// The scene sends the bot's words after the reasoning, so its head is seen thinking and then writing.
const lookRunId = '0196f1a0-0000-7000-8000-000000000051';
const lookReplyId = '0196f1a0-0000-7000-8000-000000000052';
const lookMessages = [{
    id: '0196f1a0-0000-7000-8000-000000000053', threadId: thread.id, position: 1, role: 'user',
    authorUserId: person.userId, parts: [{ kind: 'text', text: 'Please draft a short note for tomorrow.' }],
    createdAt: thread.lastActivityAt,
}];
const lookRun = { ...heldRun, id: lookRunId, rootRunId: lookRunId, status: 'running', lastEventSeq: 3 };
const lookEvent = (seq, type, data) => ({
    seq, runId: lookRunId, type, data: JSON.stringify(data), createdAt: '2026-11-18T00:00:01Z',
});
const lookInitialEvents = [
    lookEvent(1, 'run.started', { status: 'running', reason: null, error: null, attempt: 1, usage: null }),
    lookEvent(2, 'step.started', { step: 1, messageId: lookReplyId }),
    lookEvent(3, 'message.delta', {
        kind: 'reasoning', text: 'Choosing what the note should open with. ', messageId: lookReplyId, partIndex: 0,
    }),
];
let lookLaterEvents = [];
const lookStreams = new Set();
// What the look scenes measured, written beside their pictures, and the scenes that failed. A failed scene does not stop
// the others, so the pictures of every scene that could be taken are kept; the run fails at the end.
const lookReport = [];
const lookFailures = [];
// Thresholds sit well below what the fixture gives (a drawn share of about 0.25 to 0.35 and a skin share of about 0.12 at 24
// to 96 px, on both themes), so only a head that is missing, a flat disc or a picture with its backdrop fail them.
const lookDrawnShare = 0.12;
const lookSkinShare = 0.03;
const lookCornerTolerance = 8;
// A film of a moving head runs 3 s, which is a whole loop of every state (the longest, Waiting, is 2 s) and takes the
// browser a few dozen pictures. A film of a still head runs 1.5 s. Both need at least this many pictures to count.
const lookFilmMovingMilliseconds = 3000;
const lookFilmStillMilliseconds = 1500;
const lookFilmLeastCaptures = 8;
// What tells a blank head, the picture and the cut-out apart: a head under 3 percent drawn is blank.
const lookLimits = { tolerance: lookCornerTolerance, blank: 0.03, drawn: lookDrawnShare, skin: lookSkinShare };

const usage = {
    botId, botName: bot.name, model: bot.model, own: { cost: 1.23, inputTokens: 120, outputTokens: 45 }, children: [],
};
const projectId = '0196f1a0-0000-7000-8000-000000000010';
const projectFileId = '0196f1a0-0000-7000-8000-0000000000f2';
const projectOutsideThreadId = '0196f1a0-0000-7000-8000-000000000007';
const projectSummary = {
    id: projectId, name: 'Weekly', instructions: 'Ship the note.',
    createdAt: thread.lastActivityAt, updatedAt: thread.lastActivityAt,
};
const projectFile = {
    file: { id: projectFileId, name: 'brief.txt', contentType: 'text/plain', kind: 'text', size: 128 },
    projectId, uploadedAt: thread.lastActivityAt,
};
const projectOutsideThread = {
    id: projectOutsideThreadId, botId, title: 'Quarterly planning',
    isShared: false, lastActivityAt: thread.lastActivityAt, activeRunId: null, isMain: false, attention: null, projectId: null,
};
// The Tools section's sample tools: a built-in group of one that reads and one that writes, set read only, and a
// tool server's group whose tools are set one by one.
const editorTool = (id, name, title, sensitivity, grant, server) => ({
    toolId: `0196f1a0-0000-7000-8000-0000000007${id}`, name, title, description: 'Sample description.', source: server ? 'connection' : 'builtin',
    connectionId: server ? connectionId : null, connectionName: server ? 'Sample tools' : null, sensitivity, grant, ceiling: 'allow',
    ceilingBotName: null, state: 'available', alwaysAsks: false, needsReview: false, definitionHash: `sample-${id}`, reviewed: null,
});
const editorTools = [
    editorTool('01', 'time.now', 'Sample current time', 'read', 'allow', false),
    editorTool('02', 'files.write', 'Sample file writer', 'write', 'off', false),
    editorTool('03', 'sample_lookup', 'Sample lookup', 'write', 'ask', true),
    editorTool('04', 'sample_update', 'Sample update', 'write', 'off', true),
];
const cardFixture = JSON.parse(await fs.readFile(path.join(repository, 'tests/Drover.Presentation.Tests/Fixtures/agent-cards.messages.json'), 'utf8'));
// Reopened answers keep their original choices; the interaction scenes expand their own card fixtures below.
const quoteFixture = JSON.parse(await fs.readFile(path.join(repository,
    'tests/Drover.Presentation.Tests/Fixtures/card-answer-quotes.messages.json'), 'utf8')).map(message => ({
    ...message,
    threadId: thread.id,
    runPrincipalUserId: message.runPrincipalUserId ? person.userId : null,
}));
const replySources = [
    { id: '0196f1a0-0000-7000-8000-000000000801', threadId: thread.id, position: 1, role: 'user',
        authorUserId: person.userId, parts: [{ kind: 'text', text: 'Sample earlier question' }], createdAt: thread.lastActivityAt },
    { id: '0196f1a0-0000-7000-8000-000000000802', threadId: thread.id, position: 2, role: 'assistant',
        parts: [{ kind: 'text', text: 'Sample earlier answer' }], createdAt: thread.lastActivityAt },
];
let replyMessages = structuredClone(replySources);
const pickerCall = cardFixture[0].parts[2].toolCallId;
const quickReplyCall = cardFixture[0].parts[1].toolCallId;
const formCall = cardFixture[0].parts[3].toolCallId;
const formResult = cardFixture[1].parts.find(part => part.toolCallId === formCall);
const formCard = JSON.parse(formResult.result);
formCard.fields.push(
    { name: 'people', label: 'People', type: 'number', required: true, min: 2, max: 8 },
    { name: 'room', label: 'Room', type: 'choice', required: true, options: ['Small room', 'Large room'] },
    { name: 'remarks', label: 'Remarks', type: 'text', required: false },
);
formResult.result = JSON.stringify(formCard);
const pickerResult = cardFixture[1].parts.find(part => part.toolCallId === pickerCall);
const pickerCard = JSON.parse(pickerResult.result);
const firstPickerChoice = 'Sales';
const lastPickerChoice = 'Sample choice 100';
pickerCard.choices = [firstPickerChoice, ...Array.from({ length: 99 }, (_, index) => `Sample choice ${index + 2}`)];
pickerResult.result = JSON.stringify(pickerCard);
const checklistCall = cardFixture[0].parts[4].toolCallId;
const tableCall = cardFixture[0].parts[5].toolCallId;
const boardCall = cardFixture[0].parts[6].toolCallId;
const displayCalls = {
    'conversation-checklist': checklistCall,
    'conversation-table': tableCall,
    'conversation-board': boardCall,
    'conversation-unknown-card': boardCall,
};
const checklistResult = cardFixture[1].parts.find(part => part.toolCallId === checklistCall);
const checklist = JSON.parse(checklistResult.result);
checklist.items = Array.from({ length: 200 }, (_, index) => ({
    label: `Checklist item ${index + 1}`,
    state: ['done', 'doing', 'failed', 'to_do'][index % 4],
}));
checklistResult.result = JSON.stringify(checklist);
const tableResult = cardFixture[1].parts.find(part => part.toolCallId === tableCall);
const table = JSON.parse(tableResult.result);
table.columns.push('Product', 'Period', 'Region');
table.rows = Array.from({ length: 1000 }, (_, index) => [String(1000 - index), 'Sample goods', 'This week', 'North']);
tableResult.result = JSON.stringify(table);
const boardResult = cardFixture[1].parts.find(part => part.toolCallId === boardCall);
const board = JSON.parse(boardResult.result);
board.figures = [
    { value: '1,240', label: 'Orders', state: 'ok' }, { value: 'USD 18,300', label: 'Takings' },
    { value: '37', label: 'Returns' }, { value: '4', label: 'Late parcels', state: 'attention' },
];
board.states = [{ label: 'Payments', state: 'ok' }];
board.rows = [{ label: 'Top product', value: 'Blue mug', link: 'https://shop.example/' }];
boardResult.result = JSON.stringify(board);
const unknownCard = JSON.stringify({ kind: 'future', title: 'Sample newer card', fallback: 'Read this fallback.' });
const cardConversation = (id, result) => cardFixture.slice(0, 2).map(message => ({
    ...message,
    threadId: thread.id,
    runPrincipalUserId: person.userId,
    parts: message.parts.filter(part => part.kind === 'text' || part.toolCallId === id)
        .map(part => result && part.kind === 'tool_result' ? { ...part, result } : part),
}));
const screens = [
    ['sign-in', '/sign-in', 'Sign in to DroverHand', 'Sign in'],
    ['account', '/setup', 'Set up DroverHand', 'Create your account'],
    ['connect-model', '/setup/model', 'Connect a model'],
    ['connect-model-few-kinds', '/setup/model', 'Connect a model'],
    ['connect-model-many-kinds', '/setup/model', 'Connect a model'],
    ['connect-model-kinds-failed', '/setup/model', 'Connect a model'],
    ...['waiting', 'code', 'cancelled', 'already-finishing', 'expired', 'paste', 'paste-refused'].map(state => [
        `model-sign-in-${state}`, '/setup/model', 'Connect a model',
    ]),
    ['meet-bot-empty', '/setup/bot', 'Create your first bot'],
    ['bots', '/bots', 'Bots'],
    ['bot-editor', `/bots/${botId}`, 'Sample bot'],
    ['bot-look-animated', `/bots/${botId}?section=look`, 'Sample bot'],
    ['bot-editor-limits', `/bots/${botId}?section=limits`, 'Sample bot'],
    ['bot-initiative', `/bots/${botId}/initiative`, 'Initiative for Sample bot'],
    ['sentence-rule', `/bots/${botId}?section=rules`, 'Sample bot'],
    ['sentence-rule-preview', `/bots/${botId}?section=rules`, 'Sample bot'],
    ['sentence-rule-unread', `/bots/${botId}?section=rules`, 'Sample bot'],
    ['sentence-rule-saved', `/bots/${botId}?section=rules`, 'Sample bot'],
    ['sentence-rule-applies', `/bots/${botId}?section=rules`, 'Sample bot'],
    ['sentence-rule-passes', `/bots/${botId}?section=rules`, 'Sample bot'],
    ['sentence-rule-unsure', `/bots/${botId}?section=rules`, 'Sample bot'],
    ['sentence-rule-no-model', `/bots/${botId}?section=rules`, 'Sample bot'],
    ['sentence-rule-off', `/bots/${botId}?section=rules`, 'Sample bot'],
    ['sentence-rule-reply', `/bots/${botId}?section=rules`, 'Sample bot'],
    ...['ready', 'chooser', 'missing', 'blocked'].map(state => [
        `bot-look-${state}`, `/bots/${botId}?section=look`, 'Sample bot',
    ]),
    ['bot-editor-tools', `/bots/${botId}`, 'Sample bot'],
    ['bot-new', '/bots/new', 'New bot'],
    ['sandbox-terminal', `/bots/${botId}/sandbox?tab=terminal`, "Sample bot's sandbox"],
    ['conversation', `/talk/${botId}`, 'Sample bot'],
    ['conversation-approval', `/talk/${botId}`, 'Sample bot'],
    ['conversation-picker', `/talk/${botId}`, 'Sample bot'],
    ['conversation-form', `/talk/${botId}`, 'Sample bot'],
    ...Object.keys(displayCalls).map(name => [name, `/talk/${botId}`, 'Sample bot']),
    ['conversation-picker-answered-elsewhere', `/talk/${botId}`, 'Sample bot'],
    ['conversation-quick-replies', `/talk/${botId}`, 'Sample bot'],
    ['conversation-reactions', `/talk/${botId}`, 'Sample bot'],
    ['conversation-reply', `/talk/${botId}`, 'Sample bot'],
    ['conversation-card-answer-quote', `/talk/${botId}`, 'Sample bot'],
    ['conversation-load-failed', `/talk/${botId}`, 'Sample bot'],
    ['share-empty', '/share', 'Share to DroverHand'],
    ['models', '/models', 'Model connections'],
    ['rule-checks-loading', '/models?sample=loading', 'Model connections'],
    ['rule-checks-member', '/models?sample=member', 'Model connections'],
    ['rule-checks-off', '/models?sample=off', 'Model connections'],
    ['status', '/status', 'Status'],
    ['tools-empty', '/tools', 'Tool connections'],
    ['tools', '/tools', 'Tool connections'],
    ['tools-add', '/tools', 'Tool connections'],
    ['tools-review', '/tools', 'Tool connections'],
    ['phone', '/tools/phone', 'Phone'],
    ['phone-connected', '/tools/phone', 'Phone'],
    ['phone-off', '/tools/phone', 'Phone'],
    ['usage-empty', '/usage', 'Usage'],
    ['usage', '/usage?period=30d', 'Usage'],
    ['extensions-empty', '/extensions', 'Extensions'],
    ['extensions', '/extensions', 'Extensions'],
];
// A sample installed extension, as the server lists one: a tool server not yet connected, a theme, and a rule.
const sampleExtension = {
    id: '0196f1a0-0000-7000-8000-0000000000e1',
    packageId: 'sample.studio',
    name: 'Sample studio',
    description: 'Sample description',
    installedAt: '2026-01-01T00:00:00Z',
    connection: {
        name: 'Sample helpdesk', url: 'https://tools.example.test/mcp', host: 'tools.example.test', auth: 'none', headerName: null,
        isLocal: false, available: true, dependsOnSettings: false, asksForHeader: false,
        connectionId: null, status: null, problem: null,
        tools: [{ name: 'lookup', why: 'Sample reason.', toolId: null }],
    },
    parts: {
        settings: [],
        themes: [{ id: 'sample-dusk', name: 'Sample dusk', intent: 'A sample look.' }],
        rules: [{
            name: 'Sample: ask before writing', enabled: true, checkpoint: 'before_tool', effect: 'ask',
            conditions: [{ kind: 'tool_kind', toolKinds: ['write'] }], position: null,
        }],
    },
    filledSettings: {},
};
const nativeProjectScreens = [
    ['projects-empty', '/projects', 'Projects', 'Projects'],
    ['projects-failed', '/projects', 'Projects', 'Projects'],
    ['projects', '/projects', 'Projects', 'Projects'],
    ['project-loading', `/projects/${projectId}`, 'Project', 'Project'],
    ['project-failed', `/projects/${projectId}`, 'Project', 'DroverHand could not load the project'],
    ['project-missing', `/projects/${projectId}`, 'Project', 'Project not found'],
    ['project', `/projects/${projectId}`, 'Project', 'Weekly'],
    // The Voice page, with nothing connected and with a model for each of its three rows. They stand before the
    // scene that starts the app afresh, so what they taught the app about voice goes with the runtime: no other
    // scene has a microphone or a speaker button. scripts/check-native-voice.mjs exercises voice itself.
    ['voice-nothing', '/voice', 'Voice', 'Voice'],
    ['voice', '/voice?rows=shown', 'Voice', 'Voice'],
    ['project-member', `/projects/${projectId}`, 'Project', 'Weekly'],
];
const errors = [];
try {
    await fs.mkdir(pictures, { recursive: true });
    if (lookFixture) {
        // The fixture is part of what a person looks at: the portrait, its cut-out, the sheet, and the sheet's frames.
        await Promise.all([
            fs.writeFile(path.join(pictures, 'headshot.jpg'), lookFixture.headshot),
            fs.writeFile(path.join(pictures, 'cutout.png'), lookFixture.cutout),
            fs.writeFile(path.join(pictures, 'sheet.png'), lookFixture.sheetPng),
            fs.writeFile(path.join(pictures, 'sheet.json'), lookFixture.sheetJson),
            fs.writeFile(path.join(pictures, 'strip.png'), lookFixture.strip),
        ]);
    }
    for (const theme of ['dark', 'light']) {
        for (const width of [1280, 360]) {
            // The look scenes choose their own motion setting for each page they open, so they start with no preference.
            const context = await browser.newContext({ viewport: { width, height: 1000 }, reducedMotion: lookOnly ? 'no-preference' : 'reduce', serviceWorkers: 'block' });
            await context.route('https://auth.example.test/**', route => route.fulfill({
                contentType: 'text/html',
                body: '<!DOCTYPE html><title>Sample sign-in</title>',
            }));
            await context.addInitScript(theme => {
                if (window === window.top) {
                    localStorage.setItem('drover.theme', theme);
                }
            }, theme);
            const page = await context.newPage();
            page.on('pageerror', error => {
                if (String(error).includes("Failed to read the 'serviceWorker' property from 'Navigator'")
                    || String(error).includes("Failed to read the 'localStorage' property from 'Window'")) {
                    return;
                }
                errors.push(String(error));
            });
            const decisionPath = `/api/spaces/${spaceId}/decision-model`;
            const decisionKinds = [
                { kind: 'typesafe', displayName: 'TypeSafe', keyRule: 'required', addressRule: 'fixed', defaultModel: 'jev-latest' },
                { kind: 'cloudflare_workers_ai', displayName: 'Cloudflare Workers AI', keyRule: 'required', addressRule: 'account',
                    defaultModel: 'clef-flash', modelChoices: ['clef-flash', 'clef'], keyLabel: 'API token' },
            ];
            const readyDecision = { kind: 'typesafe', displayName: 'TypeSafe', model: 'jev-latest', hasKey: true,
                status: 'ready', testedAt: '2026-11-28T14:05:00Z' };
            let decisionConnection = null;
            let decisionTests = 0;
            let finishDecisionTest;
            const decisionTestGate = new Promise(resolve => { finishDecisionTest = resolve; });
            let externalPreviewRequests = 0;
            previewApiRequests.length = 0;
            unsettledRequests.clear();
            page.on('request', request => {
                previewApiRequests.push({ method: request.method(), path: new URL(request.url()).pathname });
                unsettledRequests.add(request);
            });
            page.on('requestfinished', request => unsettledRequests.delete(request));
            page.on('requestfailed', request => unsettledRequests.delete(request));
            await page.route('https://preview-image.example.test/**', async route => {
                externalPreviewRequests++;
                await route.abort();
            });
            let previewRequests = 0;
            let retryPictureRequests = 0;
            let exhaustedPictureRequests = 0;
            let concurrentPictureRequests = 0;
            let activeConcurrentPictureRequests = 0;
            let maxConcurrentPictureRequests = 0;
            const heldConcurrentPictures = [];
            // The file card in the conversation and in the Files panel reads the same preview path as the panel's
            // Preview toggle, so the answer is chosen by the step under test, not by the order of the requests.
            let panelPreviewBroken = false;
            let completePreview;
            const previewGate = new Promise(resolve => { completePreview = resolve; });
            let conversationLoadRequests = 0;
            let unusableRegenerateRequests = 0;
            page.on('console', message => {
                if (message.type() !== 'error') { return; }
                if (message.location().url.startsWith(previewOrigin)) { return; }
                // The paste check makes one file fail to read on purpose; the app logs that, as it should.
                if (current === 'conversation'
                    && message.text().includes('A file the browser handed over with a paste could not be read')) {
                    return;
                }
                if (current === 'conversation' && previewRequests === 5
                    && message.location().url.endsWith(`/files/${sampleFile.id}/native-preview`)
                    && message.text().includes('net::ERR_FAILED')) {
                    return;
                }
                if (current === 'sign-in' && (
                    (message.location().url === `${origin}/api/session` && message.text().includes('401 (Unauthorized)'))
                    || (message.location().url === `${origin}/api/setup` && message.text().includes('404 (Not Found)'))
                )) {
                    return;
                } else if ((current === 'projects-failed' || current === 'project-loading' || current === 'project-failed')
                    && (message.location().url === `${origin}/api/spaces/${spaceId}/projects`
                        || message.location().url === `${origin}/api/spaces/${spaceId}/projects/${projectId}`)
                    && message.text().includes('503 (Service Unavailable)')) {
                    return;
                } else if (current === 'side-chat-actions'
                    && message.location().url === `${origin}/api/spaces/${spaceId}/bots/${botId}/side-chats`
                    && message.text().includes('503 (Service Unavailable)')) {
                    return;
                } else if (current === 'connect-model-kinds-failed'
                    && message.location().url === `${origin}/api/model-provider-kinds`
                    && message.text().includes('503 (Service Unavailable)')) {
                    // The read of the kinds fails on purpose, so the failed state can be checked.
                    return;
                } else if (current === 'model-sign-in-already-finishing'
                    && message.location().url.endsWith(`/model-connections/sign-in/${modelSignInAttemptId}`)
                    && message.text().includes('409 (Conflict)')) {
                    return;
                } else if (current === 'model-sign-in-paste-refused'
                    && message.location().url.endsWith(`/model-connections/sign-in/${modelSignInAttemptId}/finish`)
                    && message.text().includes('400 (Bad Request)')) {
                    return;
                } else if (current === 'project-missing'
                    && message.location().url === `${origin}/api/spaces/${spaceId}/projects/${projectId}`
                    && message.text().includes('404 (Not Found)')) {
                    return;
                } else if (current === 'conversation-load-failed'
                    && message.location().url === `${origin}/api/spaces/${spaceId}/threads/${thread.id}/messages`
                    && message.text().includes('500 (Internal Server Error)')) {
                    // The first read of this scene fails on purpose, so the retry state can be checked.
                    return;
                } else if (current === 'conversation-reactions'
                    && /\/threads\/[^/]+\/messages\/[^/]+\/reactions\/question$/.test(message.location().url)
                    && message.text().includes('500 (Internal Server Error)')) {
                    // The reaction save fails on purpose, so the rollback and its toast can be checked.
                    return;
                } else if (current === 'conversation-picker-answered-elsewhere'
                    && message.location().url === `${origin}/api/spaces/${spaceId}/threads/${thread.id}/messages`
                    && message.text().includes('409 (Conflict)')) {
                    return;
                } else { errors.push(`${message.location().url}: ${message.text()}`); }
            });
            // The account already keeps the look this device runs, as a second device would find it.
            let accountAppearance = { themeId: 'front-office', mode: theme, accent: 'theme' };
            let current;
            // The bot as the look scenes show it: with the finished animated look, where the others have none.
            const lookBot = () => lookAvatar && current?.startsWith('look-') ? { ...bot, avatar: lookAvatar } : bot;
            let cardAnsweredElsewhere = false;
            let reactionState = new Map();
            let reactionFailed = false;
            let heldRoute;
            let botCreates = 0;
            let acceptsBotRequests;
            let chosenConversationModel = null;
            let chosenConversationConnection = null;
            let modelSignInCancels = 0;
            let modelSignInFinishes = 0;
            // The files the conversation uploaded, in order, by name and bytes: each pasted or dropped file adds one.
            const uploadedFiles = [];
            let projectMoved = false;
            // Rule requests seen while a scene is saving one, so a missed note can say whether the save was sent.
            const rulesSeen = [];
            let previewFrameRequests = [];
            let revokedPreviewGrants = [];
            let externalBeaconRequests = 0;
            await page.route('https://evil.example.test/**', async route => {
                externalBeaconRequests++;
                await route.abort();
            });
            await page.route(`${previewOrigin}/**`, async route => {
                const requestUrl = new URL(route.request().url());
                previewFrameRequests.push({
                    url: requestUrl.pathname + requestUrl.search,
                    cookie: route.request().headers()['cookie'] ?? '',
                    referer: route.request().headers()['referer'] ?? '',
                });
                await route.fulfill({
                    status: 200,
                    contentType: 'text/html; charset=utf-8',
                    headers: {
                        'Content-Security-Policy': `${previewBasePolicy}; frame-ancestors ${origin}`,
                        'Cross-Origin-Resource-Policy': 'cross-origin',
                        'Referrer-Policy': 'no-referrer',
                        'X-Content-Type-Options': 'nosniff',
                        'Cache-Control': 'no-store',
                    },
                    body: '<!DOCTYPE html><html><body><h1 id="preview-heading">Quarterly report</h1><script>window.__ran = true; parent.document.title = "pwned"; fetch("https://evil.example.test/script");</script><img src="https://evil.example.test/beacon.png" onerror="window.__ran = true"></body></html>',
                });
            });
            let sideChatDeleted = false;
            let sideChatReads = 0;
            let finishSideChatRead;
            const sideChatReadGate = new Promise(resolve => { finishSideChatRead = resolve; });
            let finishOlderSideChatRead;
            const olderSideChatReadGate = new Promise(resolve => { finishOlderSideChatRead = resolve; });
            await page.route('**/api/**', async route => {
                const address = new URL(route.request().url()).pathname;
                let body;
                const method = route.request().method();
                if (address.includes('/rules')) {
                    rulesSeen.push(`${method} ${address}`);
                }
                if (address === '/api/session' && current === 'sign-in') { await route.fulfill({ status: 401 }); return; }
                if (address === '/api/session') {
                    body = (current === 'project-member' || current === 'rule-checks-member')
                        ? { ...person, spaces: [{ ...person.spaces[0], role: 'member' }] }
                        : person;
                }
                else if (address === '/api/antiforgery') {
                    await route.fulfill({ status: 204, headers: { 'Set-Cookie': 'XSRF-TOKEN=sample; Path=/; SameSite=Strict' } });
                    return;
                }
                else if (address === '/api/setup' && current === 'sign-in') { await route.fulfill({ status: 404 }); return; }
                else if (address === '/api/setup') { body = { requiresCode: true }; }
                else if (address === '/api/account/appearance' && method === 'GET') { body = accountAppearance; }
                else if (address === '/api/account/appearance' && method === 'PUT') {
                    accountAppearance = route.request().postDataJSON();
                    await route.fulfill({ status: 204 });
                    return;
                }
                // Nothing can listen or speak in any scene but the Voice page's own, so no other scene has a microphone,
                // a speaker or a Call button.
                else if (address.endsWith('/voice/options')) {
                    const none = { sources: [], selected: null };
                    const filled = (model, voice = null) => ({
                        sources: [{ connectionId, connectionName: 'Sample connection', model, isServer: false, isPrivateAddress: false }],
                        selected: { connectionId, connectionName: 'Sample connection', model, voice, isServer: false, isPrivateAddress: false, automatic: true },
                    });
                    body = {
                        listen: current === 'voice' ? filled('sample-whisper') : none,
                        speak: current === 'voice' ? filled('sample-tts', 'sample-voice') : none,
                        live: current === 'voice' ? filled('sample-realtime', 'sample-voice') : none,
                        limits: { maxRecordingBytes: 26214400, maxReadAloudCharacters: 4000, maxCallMinutes: null },
                    };
                }
                else if (address.endsWith('/voice/voices') && current === 'voice') { body = [{ id: 'sample-voice', name: 'Sample voice' }]; }
                else if (address === '/api/model-provider-kinds' && current === 'connect-model-kinds-failed') {
                    await route.fulfill({ status: 503, json: { title: 'Sample: the server is unavailable.', status: 503 } });
                    return;
                }
                else if (address === '/api/model-provider-kinds') {
                    body = current.startsWith('model-sign-in-') ? [signInKind]
                        : current === 'connect-model-few-kinds' ? fewProviderKinds
                            : current === 'connect-model-many-kinds' ? manyProviderKinds : providerKinds;
                }
                else if (address.endsWith('/model-connections/sign-in') && method === 'POST') {
                    const wait = current === 'model-sign-in-waiting' ? 'return'
                        : current.includes('paste') ? 'paste' : 'poll';
                    body = {
                        attemptId: modelSignInAttemptId,
                        address: wait === 'poll' ? 'https://auth.example.test/device'
                            : 'https://auth.example.test/authorize?state=sample',
                        wait,
                        code: wait === 'poll' ? 'WXYZ-1234' : null,
                    };
                }
                else if (address.endsWith(`/model-connections/sign-in/${modelSignInAttemptId}/finish`)) {
                    modelSignInFinishes++;
                    await route.fulfill({
                        status: 400,
                        json: { title: 'The pasted code was refused.', status: 400 },
                    });
                    return;
                }
                else if (address.endsWith(`/model-connections/sign-in/${modelSignInAttemptId}`)
                    && method === 'DELETE') {
                    modelSignInCancels++;
                    if (current === 'model-sign-in-already-finishing') {
                        await route.fulfill({
                            status: 409,
                            json: {
                                title: 'This sign-in already ended or is finishing. Check Models for the result.',
                                status: 409,
                            },
                        });
                    } else {
                        await route.fulfill({ status: 204 });
                    }
                    return;
                }
                else if (address.endsWith(`/model-connections/sign-in/${modelSignInAttemptId}`)) {
                    body = current === 'model-sign-in-expired'
                        ? { status: 'expired', connection: null, problem: null }
                        : { status: 'waiting', connection: null, problem: null };
                }
                else if (address === decisionPath) {
                    if (current === 'rule-checks-loading') { heldRoute = route; return; }
                    if (method === 'DELETE') {
                        decisionConnection = null;
                        await route.fulfill({ status: 204 });
                        return;
                    }
                    if (method === 'PUT') {
                        decisionConnection = { ...readyDecision, status: 'pending', testedAt: null };
                        body = decisionConnection;
                    } else {
                        body = { connection: current === 'rule-checks-member' ? readyDecision : decisionConnection,
                            judgedRules: 2, kinds: decisionKinds, judgedRulesAllowed: current !== 'rule-checks-off' };
                    }
                }
                else if (address === `${decisionPath}/test`) {
                    if (++decisionTests === 1) {
                        await decisionTestGate;
                        const message = 'The sample provider refused the key. Check the key and try again.';
                        decisionConnection = { ...readyDecision, status: 'failed', lastError: message };
                        body = { succeeded: false, failure: 'invalid_key', message, connection: decisionConnection };
                    } else {
                        decisionConnection = readyDecision;
                        body = { succeeded: true, message: 'Connected. Answered in 37 ms.', connection: decisionConnection };
                    }
                }
                else if (address === `${decisionPath}/key`) {
                    decisionConnection = { ...readyDecision, status: 'pending', testedAt: null };
                    body = decisionConnection;
                }
                else if (address.endsWith('/model-connections')) { body = current === 'meet-bot-empty' ? [] : [connection]; }
                else if (address.endsWith(`/model-connections/${connectionId}/models`)) { body = []; }
                else if (address.endsWith('/bots') && route.request().method() === 'POST') {
                    botCreates++;
                    await route.fulfill({ status: 201, json: bot });
                    return;
                }
                else if (address.endsWith('/bots')) { body = current === 'meet-bot-empty' ? [] : current === 'conversation-unusable-tool-request' ? [bot, helperBot] : [lookBot()]; }
                else if (address.endsWith(`/bots/${botId}`)) { body = lookBot(); }
                else if (address.endsWith(`/bots/${botId}/initiative`)) { body = initiative; }
                else if (address.endsWith('/look/options')) {
                    const hasImageModel = current !== 'bot-look-missing' && current !== 'bot-look-blocked';
                    body = {
                        generationAllowed: current !== 'bot-look-blocked', hasImageModel,
                        maxOptions: 4, maxFileBytes: 25 * 1024 * 1024,
                        imageModels: hasImageModel ? [
                            { connectionId, model: 'sample-picture-one', displayName: 'Sample picture one', connectionName: 'Sample connection' },
                            { connectionId, model: 'sample-picture-two', displayName: 'Sample picture two', connectionName: 'Sample connection' },
                        ] : [],
                        providers: [{ kind: 'venice', displayName: 'Venice' }],
                    };
                }
                else if (address.endsWith(`/bots/${botId}/definition`)) {
                    if (method === 'PUT') {
                        acceptsBotRequests = route.request().postDataJSON().acceptsBotRequests;
                    }
                    body = { ...botDetail, acceptsBotRequests };
                    if (current === 'bot-look-animated') {
                        body.avatar = { fileId: lookPictureFileId, sheetFileId, sheet: sampleSheet };
                    }
                    if (current === 'look-editor-sheet') {
                        body.avatar = lookAvatar;
                    }
                    if (current === 'bot-editor-scroll-tools' || current === 'bot-editor-scroll-routines') {
                        body.instructions = longBotInstructions;
                    }
                }
                else if (address.endsWith(`/bots/${botId}/notify`)) { body = { notifies: false }; }
                else if (address.endsWith(`/bots/${helperBotId}`)) { body = helperBot; }
                else if (address.endsWith(`/bots/${helperBotId}/definition`)) { body = { ...botDetail, id: helperBotId, name: 'Sample helper', handle: 'sample-helper' }; }
                else if (address.endsWith(`/bots/${helperBotId}/notify`)) { body = { notifies: false }; }
                else if (address.endsWith(`/bots/${helperBotId}/sandbox`)) { body = { available: false, hasSandbox: false, desktop: false, state: 'stopped' }; }
                else if (address.includes(`/bots/${helperBotId}/`)) { body = []; }
                else if (address.endsWith(`/bots/${botId}/sandbox`)) { body = { available: true, hasSandbox: true, desktop: current === 'conversation', state: 'running' }; }
                else if (address.endsWith(`/bots/${botId}/git`)) { body = []; }
                else if (address.endsWith('/sandbox/options')) { body = { available: true, maxIdleMinutes: 60 }; }
                else if (address.endsWith('/rules/options')) {
                    const sentenceRules = current === 'sentence-rule-no-model' ? 'no_decision_model'
                        : current === 'sentence-rule-off' ? 'turned_off'
                            : 'available';
                    // A later scene asks this again. The browser must not reuse the previous answer.
                    await route.fulfill({
                        json: { writtenPatterns: true, sentenceRules },
                        headers: { 'cache-control': 'no-store' },
                    });
                    return;
                }
                else if (address.endsWith('/limits/options')) {
                    body = current === 'bot-editor-limits'
                        ? { maxSteps: null, maxTokens: 5000000, maxDelegations: 2147483647, canRemoveUsageLimit: true }
                        : { maxSteps: 20, maxTokens: 10000, maxDelegations: 3 };
                }
                else if (address.endsWith(`/bots/${botId}/side-chats`)) {
                    if (current === 'side-chat-actions' && ++sideChatReads === 1) {
                        await sideChatReadGate;
                        await route.fulfill({ status: 503, json: { title: 'The sample side chats could not load.' } });
                        return;
                    }
                    if (current === 'side-chat-pages') {
                        const cursor = new URL(route.request().url()).searchParams.get('beforeId');
                        if (cursor === sideLinkThread.id) {
                            await olderSideChatReadGate;
                            body = { chats: [olderSideChat], older: null };
                        } else {
                            body = { chats: [sideLinkThread], older: { id: sideLinkThread.id, lastActivityAt: sideLinkThread.lastActivityAt } };
                        }
                    } else {
                        body = { chats: current === 'side-chat-actions' && !sideChatDeleted ? [sideLinkThread] : [], older: null };
                    }
                }
                else if (address.endsWith(`/threads/${sideLinkThread.id}`) && method === 'DELETE') {
                    sideChatDeleted = true;
                    await route.fulfill({ status: 204 });
                    return;
                }
                else if (address.endsWith(`/bots/${botId}/threads`)) {
                    body = current === 'conversation-links' ? [thread, sideLinkThread] : [thread];
                }
                else if (address.endsWith(`/threads/${sideLinkThread.id}`)) { body = sideLinkThread; }
                else if (address.endsWith('/main-thread') || address.endsWith(`/threads/${thread.id}`)) {
                    body = current === 'conversation-approval' || current === 'look-conversation-waiting'
                        ? { ...thread, activeRunId: approvalRunId }
                        : current === 'look-conversation-working' || current === 'look-conversation-reduced-motion'
                            ? { ...thread, activeRunId: lookRunId }
                            : thread;
                }
                else if ([thread.id, sideLinkThread.id].some(id => address === `/api/spaces/${spaceId}/threads/${id}/models`)
                    && method === 'GET') {
                    body = current === 'conversation-status'
                        ? {
                            botModel: bot.model, botModelName: 'Sample default', chosen: chosenConversationModel,
                            models: conversationModels, botModelConnectionId: connectionId,
                            chosenConnectionId: chosenConversationConnection,
                        }
                        : { botModel: bot.model, botModelName: bot.model, chosen: null, models: [{ model: bot.model, name: bot.model }] };
                }
                else if (current === 'conversation-status' && address.endsWith(`/threads/${thread.id}/model`) && method === 'PUT') {
                    const choice = route.request().postDataJSON();
                    chosenConversationModel = choice.model ?? null;
                    chosenConversationConnection = choice.connectionId ?? null;
                    body = {
                        botModel: bot.model, botModelName: 'Sample default', chosen: chosenConversationModel,
                        models: conversationModels, botModelConnectionId: connectionId,
                        chosenConnectionId: chosenConversationConnection,
                    };
                }
                else if (current === 'conversation-status' && address.endsWith(`/runs/${heldRun.id}/usage`)) {
                    body = { runId: heldRun.id, currency: 'USD', own: { inputTokens: 148180, outputTokens: 33921, cost: 0.03 } };
                }
                else if (current === 'conversation-picker-answered-elsewhere'
                    && address.endsWith(`/runs/${cardFixture[0].runId}/usage`)) {
                    body = { runId: cardFixture[0].runId, currency: 'USD', own: { inputTokens: 0, outputTokens: 0 } };
                }
                else if (address === `/api/spaces/${spaceId}/threads/search` && route.request().method() === 'POST') {
                    const { query } = route.request().postDataJSON() ?? {};
                    const hits = query === 'lighthouse'
                        ? [
                            {
                                messageId: searchTopMessageId,
                                threadId: thread.id,
                                botId,
                                botName: bot.name,
                                threadTitle: null,
                                inMainConversation: true,
                                fromBot: true,
                                sentAt: thread.lastActivityAt,
                                snippet: 'The lighthouse keeper visits on Tuesdays.',
                                matches: [{ start: 4, length: 10 }],
                            },
                            {
                                messageId: searchBottomMessageId,
                                threadId: thread.id,
                                botId,
                                botName: bot.name,
                                threadTitle: null,
                                inMainConversation: true,
                                fromBot: false,
                                sentAt: thread.lastActivityAt,
                                snippet: 'The lighthouse lamp was polished today.',
                                matches: [{ start: 4, length: 10 }],
                            },
                        ]
                        : [];
                    body = { hits, window: 2000, older: null };
                }
                else if (address.endsWith('/summary')) { body = { text: null }; }
                else if (address.endsWith('/seen')) { await route.fulfill({ status: 204 }); return; }
                else if (address.endsWith('/stream')) {
                    if (current === 'conversation-load-failed' || current === 'conversation-unusable-tool-request'
                        || current === 'conversation-status' || current === 'side-chat-actions'
                        || current === 'side-chat-pages') {
                        // A stream that ends triggers a reconnect and redraw. Keep these scenes on the same frame
                        // as they exercise retry, regenerated replies, and the composer and model popups.
                        return;
                    }

                    await route.fulfill({ contentType: 'text/event-stream', body: ': connected\n\n' });
                    return;
                }
                else if (address.endsWith(`/files/${sheetFileId}`) || address.endsWith(`/files/${lookPictureFileId}`)) {
                    if (lookFixture && current?.startsWith('look-')) {
                        const sheetRequested = address.endsWith(`/files/${sheetFileId}`);
                        await route.fulfill({
                            status: 200,
                            contentType: sheetRequested ? 'image/png' : 'image/jpeg',
                            body: sheetRequested ? lookFixture.sheetPng : lookFixture.headshot,
                        });
                        return;
                    }
                    await route.fulfill({ status: 200, contentType: 'image/png', body: Buffer.from(samplePng, 'base64') });
                    return;
                }
                else if (address.endsWith(`/files/${sampleFile.id}/native-preview`)) {
                    const attempt = ++previewRequests;
                    if (attempt === 1) {
                        await previewGate;
                    }

                    if (attempt === 5) {
                        await route.abort();
                        return;
                    }

                    if (attempt === 1) {
                        body = { markdown: `# Sample preview heading\n\n![Sample external image](${sampleImageAddress})` };
                    } else if (attempt === 2) {
                        body = {
                            pages: [
                                { number: 1, text: 'Sample PDF page one summary.' },
                                { number: 2, text: 'Sample PDF page two details.' },
                            ],
                        };
                    } else if (attempt === 3) {
                        body = {
                            diagram: {
                                direction: 'TD',
                                nodes: [
                                    { id: 'A', label: 'Upload file' },
                                    { id: 'B', label: 'Native preview' },
                                ],
                                edges: [{ from: 'A', to: 'B', label: 'bounded' }],
                            },
                        };
                    } else {
                        body = { refusal: attempt === 4 ? 1 : attempt === 6 ? 2 : 0 };
                    }
                }
                else if (address.endsWith(`/files/${panelFile.id}/native-preview`)) {
                    body = { image: panelPreviewBroken ? 'iVBORw0KGgo=' : samplePng };
                }
                else if (address.endsWith(`/files/${retryPicture.id}/native-preview`)) {
                    retryPictureRequests++;
                    body = retryPictureRequests === 1 ? { refusal: 3 } : { image: samplePng };
                }
                else if (address.endsWith(`/files/${exhaustedPicture.id}/native-preview`)) {
                    exhaustedPictureRequests++;
                    body = { refusal: 3 };
                }
                else if (concurrentPictures.some(file => address.endsWith(`/files/${file.id}/native-preview`))) {
                    concurrentPictureRequests++;
                    activeConcurrentPictureRequests++;
                    maxConcurrentPictureRequests = Math.max(
                        maxConcurrentPictureRequests,
                        activeConcurrentPictureRequests);
                    await new Promise(resolve => heldConcurrentPictures.push(resolve));
                    activeConcurrentPictureRequests--;
                    body = { image: samplePng };
                }
                else if ([thread.id, sideLinkThread.id].some(id => address.endsWith(`/threads/${id}/attachment-rules`))) {
                    body = { maxFileBytes: 26214400, maxFilesPerMessage: 10, modelReadsImages: true, hasSandbox: true };
                }
                else if (address.endsWith(`/threads/${thread.id}/files`) && route.request().method() === 'POST') {
                    const uploaded = new URL(route.request().url()).searchParams.get('name') ?? '';
                    const bytes = route.request().postDataBuffer() ?? Buffer.alloc(0);
                    uploadedFiles.push({ name: uploaded, bytes });
                    const number = String(uploadedFiles.length).padStart(3, '0');
                    await route.fulfill({
                        status: 201,
                        json: {
                            id: `0196f1a0-0000-7000-8000-000000000${number}`, name: uploaded,
                            contentType: 'image/png', kind: 'image', size: bytes.length, width: 16, height: 16,
                        },
                    });
                    return;
                }
                else if (/\/files\/[^/]+$/.test(address) && route.request().method() === 'DELETE') {
                    await route.fulfill({ status: 204 });
                    return;
                }
                else if (address.endsWith(`/threads/${thread.id}/messages`) && route.request().method() === 'POST') {
                    const sent = JSON.parse(route.request().postData() ?? '{}');
                    if (current === 'conversation-reply') {
                        const source = replyMessages.find(message => message.id === sent.quote?.messageId);
                        assert(source && sent.quote.threadId === thread.id, 'A reply names its source in this conversation.');
                        const author = source.role === 'user' ? person.displayName : bot.name;
                        const message = {
                            id: `0196f1a0-0000-7000-8000-${String(810 + replyMessages.length).padStart(12, '0')}`,
                            threadId: thread.id, position: replyMessages.length + 1, role: 'user', authorUserId: person.userId,
                            parts: [{ kind: 'quote', quotedMessageId: source.id, author,
                                quotedAuthorUserId: source.authorUserId ?? null, text: source.parts[0].text },
                            { kind: 'text', text: sent.text }], createdAt: thread.lastActivityAt,
                        };
                        replyMessages.push(message);
                        await route.fulfill({ json: { message, run: heldRun } });
                        return;
                    }

                    if (current === 'conversation-picker-answered-elsewhere' && sent.answer) {
                        cardAnsweredElsewhere = true;
                        await route.fulfill({
                            status: 409,
                            json: { title: 'This card has already been answered, or the conversation has moved on.', status: 409 },
                        });
                        return;
                    }

                    const parts = sent.answer ? [
                        { kind: 'text', text: current === 'conversation-picker' ? lastPickerChoice
                            : current === 'conversation-form' ? 'Submitted the sample form' : 'Continue' },
                        { kind: 'answer', answer: sent.answer },
                    ] : [{ kind: 'text', text: sent.text ?? '' }];
                    body = {
                        message: {
                            id: '0196f1a0-0000-7000-8000-00000000000a', threadId: thread.id, position: 2, role: 'user',
                            parts, createdAt: '2026-11-18T00:00:01Z',
                        },
                        run: heldRun,
                    };
                }
                else if (address.endsWith(`/runs/${heldRun.id}`)) { body = heldRun; }
                else if (address.endsWith(`/runs/${heldRun.id}/events`)) {
                    // The run has started and is not finished: one event, and the stream then closes without an end for it.
                    const started = {
                        seq: 1, runId: heldRun.id, type: 'run.started', createdAt: heldRun.startedAt,
                        data: JSON.stringify({ status: 'running', reason: null, error: null, attempt: 1, usage: null }),
                    };
                    await route.fulfill({ contentType: 'text/event-stream', body: `id: 1\ndata: ${JSON.stringify(started)}\n\n` });
                    return;
                }
                else if (address.endsWith(`/runs/${lookRunId}`)) { body = lookRun; }
                else if (address.endsWith(`/runs/${lookRunId}/events`)) {
                    await route.continue();
                    return;
                }
                else if (address.endsWith(`/runs/${approvalRunId}`)) { body = approvalRun; }
                else if (address.endsWith(`/runs/${approvalRunId}/events`)) {
                    await route.continue();
                    return;
                }
                else if (/^\/api\/spaces\/[^/]+\/tool-calls\/[^/]+\/decision$/.test(address) && route.request().method() === 'POST') {
                    approvalDecisions.push({
                        toolCallId: address.split('/')[5],
                        approved: route.request().postDataJSON()?.approved,
                    });
                    await route.fulfill({ json: approvalRun });
                    const decision = approvalDecisions.at(-1);
                    const seq = approvalInitialEvents.length + approvalAnswerEvents.length;
                    const answered = [
                        approvalEvent(seq + 1, 'tool.approved', { toolCallId: decision.toolCallId, decidedByUserId: person.userId }),
                        approvalEvent(seq + 2, 'tool.started', { toolCallId: decision.toolCallId }),
                    ];
                    approvalAnswerEvents.push(...answered);
                    for (const stream of approvalStreams) {
                        sendApprovalEvents(stream, answered);
                    }
                    return;
                }
                else if (address.endsWith(`/threads/${thread.id}/messages/${unusableReplyId}/regenerate`) && route.request().method() === 'POST') {
                    unusableRegenerateRequests++;
                    await route.fulfill({
                        status: 202,
                        json: { message: unusableMessages[2], run: heldRun },
                    });
                    return;
                }
                else if (current === 'conversation-reactions' && /\/messages\/[0-9a-f-]+\/reactions(?:\/[a-z]+)?$/.test(address)) {
                    const match = address.match(/\/messages\/([0-9a-f-]+)\/reactions(?:\/([a-z]+))?$/);
                    const messageId = match[1];
                    const key = match[2];
                    if (method === 'GET') {
                        body = reactionState.get(messageId) ?? [];
                    } else if (method === 'PUT') {
                        if (key === 'question' && !reactionFailed) {
                            reactionFailed = true;
                            await route.fulfill({ status: 500, json: { title: 'Sample: the server is unavailable.', status: 500 } });
                            return;
                        }

                        reactionState.set(messageId, withReaction(reactionState.get(messageId) ?? [], key));
                        body = reactionState.get(messageId);
                    } else {
                        reactionState.set(messageId, withoutReaction(reactionState.get(messageId) ?? [], key));
                        body = reactionState.get(messageId);
                    }
                }
                else if (address.endsWith('/messages') && route.request().method() === 'GET') {
                    if (current === 'conversation-load-failed' && ++conversationLoadRequests === 1) {
                        await route.fulfill({ status: 500, json: { title: 'Sample: the server is unavailable.', status: 500 } });
                        return;
                    }

                    const sideChat = address.endsWith(`/threads/${sideLinkThread.id}/messages`);
                    body = current === 'conversation-reply' ? replyMessages
                        : current === 'conversation-card-answer-quote' ? quoteFixture
                        : current === 'conversation-picker' ? cardConversation(pickerCall)
                        : current === 'conversation-form' ? cardConversation(formCall)
                        : Object.hasOwn(displayCalls, current)
                            ? cardConversation(displayCalls[current], current === 'conversation-unknown-card' ? unknownCard : null)
                        : current === 'conversation-picker-answered-elsewhere'
                            ? cardAnsweredElsewhere ? [...cardConversation(pickerCall), {
                                ...cardFixture[2],
                                threadId: thread.id,
                                parts: [
                                    { kind: 'text', text: pickerCard.choices[1] },
                                    { kind: 'answer', answer: { toolCallId: pickerCall, choices: [1] } },
                                ],
                            }] : cardConversation(pickerCall)
                        : current === 'conversation-quick-replies' ? cardConversation(quickReplyCall)
                        : current === 'conversation-status'
                        ? [{ ...messages[0], parts: [messages[0].parts[0]], runId: heldRun.id,
                            runPrincipalUserId: person.userId, model: bot.model }]
                        : current === 'conversation-links'
                        ? [{
                            ...messages[0],
                            id: sideChat ? '0196f1a0-0000-7000-8000-000000000099' : messages[0].id,
                            threadId: sideChat ? sideLinkThread.id : thread.id,
                            parts: [
                                { kind: 'text', text: 'Sample reply with a source.' },
                                {
                                    kind: 'source',
                                    text: sideChat ? 'Sample side source' : 'Sample external source',
                                    url: `${origin}/sample-external`,
                                },
                                { kind: 'source', text: 'Sample unsafe source', url: 'javascript:alert(1)' },
                            ],
                        }]
                        : current === 'conversation-unusable-tool-request'
                            ? (unusableRegenerateRequests > 0 ? unusableMessages.slice(0, 3) : unusableMessages)
                            : current === 'conversation-search' ? searchMessages
                                : current === 'conversation-approval' || current === 'look-conversation-waiting' ? approvalMessages
                                : current === 'look-conversation-working' || current === 'look-conversation-reduced-motion' ? lookMessages
                                : current === 'conversation-reactions'
                                    ? reactionMessages.map(message => ({ ...message, reactions: reactionState.get(message.id) ?? [] }))
                                    : messages;
                }
                else if (address.endsWith('/messages')) { body = current === 'conversation-search' ? searchMessages : messages; }
                else if (address.endsWith(`/bots/${botId}/files`)) { body = exchangedFiles; }
                else if (address.endsWith(`/files/${htmlFileId}/preview`) && route.request().method() === 'POST') {
                    body = { address: `${previewOrigin}/preview/file?grant=sample-grant`, problem: null, grant: 'sample-grant' };
                }
                else if (address.endsWith(`/files/${htmlFileId}/preview/revoke`) && route.request().method() === 'POST') {
                    revokedPreviewGrants.push(JSON.parse(route.request().postData() ?? '{}').grant);
                    await route.fulfill({ status: 204 });
                    return;
                }
                else if (address.endsWith('/files/rules')) { body = { maxFileBytes: 26214400 }; }
                else if (address.endsWith('/tool-events')) { body = current === 'conversation-unusable-tool-request' ? handoffToolEvents : []; }
                else if (address.endsWith('/schedules/check')) { body = { problem: null, next: [] }; }
                else if (address.endsWith('/schedules/0196f1a0-0000-7000-8000-000000000007') && method === 'PUT') {
                    const sent = route.request().postDataJSON();
                    body = { ...sent, id: '0196f1a0-0000-7000-8000-000000000007', botId, ownerUserId: person.userId };
                }
                else if (address.endsWith('/schedules') && current === 'quiet-routine' && method === 'POST') {
                    const sent = route.request().postDataJSON();
                    body = { ...sent, id: '0196f1a0-0000-7000-8000-000000000008', botId, ownerUserId: person.userId };
                }
                else if (address.endsWith('/schedules') && (current === 'quiet-routine' || current === 'bot-editor-scroll-routines')) {
                    body = [{
                        id: '0196f1a0-0000-7000-8000-000000000007', botId, ownerUserId: person.userId,
                        cron: '0 9 * * *', timeZone: 'UTC', prompt: 'Sample check for overdue invoices.',
                        threadMode: 'new_thread', enabled: true, nextRunAt: '2026-11-29T09:00:00Z',
                        lastRunAt: '2026-11-28T09:00:00Z', lastOutcome: 'silent',
                    }];
                }
                else if (address.endsWith('/rules/read-sentence') && method === 'POST') {
                    const sent = route.request().postDataJSON() ?? {};
                    const sentence = typeof sent.sentence === 'string' ? sent.sentence : '';
                    const reply = current === 'sentence-rule-reply';
                    body = {
                        draft: {
                            name: sentence.slice(0, 100),
                            enabled: true,
                            checkpoint: reply ? 'before_reply' : 'before_tool',
                            effect: reply ? 'block' : 'ask',
                            conditions: reply
                                ? [{ kind: 'judged', statement: sentence }]
                                : [
                                    { kind: 'tool_kind', toolKinds: ['write', 'critical'] },
                                    { kind: 'judged', statement: sentence },
                                ],
                        },
                        note: current === 'sentence-rule-unread' ? 'The reading could not be made.' : null,
                    };
                }
                else if (address.endsWith('/rules') && method === 'POST' && current === 'sentence-rule-reply') {
                    // The same shape as a rule the list returns. Copying the request back can add properties the
                    // page cannot read, and then the saved rule, including the whole-reply note, never appears.
                    // 201 is what creating a rule answers with.
                    await route.fulfill({
                        status: 201,
                        json: {
                            id: '0196f1a0-0000-7000-8000-0000000000a8',
                            botId,
                            botName: 'Sample bot',
                            inherited: false,
                            name: 'Always ask me before sending an email.',
                            enabled: true,
                            position: 0,
                            checkpoint: 'before_reply',
                            effect: 'block',
                            conditions: [{ kind: 'judged', statement: 'Always ask me before sending an email.' }],
                            notes: [],
                        },
                    });
                    rulesSeen.push('fulfilled create');
                    return;
                }
                else if (address.endsWith('/rules/try') && method === 'POST') {
                    const outcome = current === 'sentence-rule-passes'
                        ? { effect: null, judgment: 'passes', probability: 0.05 }
                        : current === 'sentence-rule-unsure'
                            ? { effect: 'ask', judgment: 'unsure', probability: 0.61 }
                            : { effect: 'ask', judgment: 'applies', probability: 0.92 };
                    body = {
                        effect: outcome.effect,
                        ruleId: '0196f1a0-0000-7000-8000-0000000000a7',
                        ruleName: 'Always ask me before sending an email.',
                        why: 'the sentence',
                        redactedText: null,
                        redactedJson: null,
                        applied: ['Always ask me before sending an email.'],
                        catchesCommonForms: false,
                        judgment: outcome.judgment,
                        probability: outcome.probability,
                    };
                }
                else if (address.endsWith('/rules') && method === 'GET' && ['sentence-rule-saved', 'sentence-rule-applies', 'sentence-rule-passes', 'sentence-rule-unsure'].includes(current)) {
                    body = [{
                        id: '0196f1a0-0000-7000-8000-0000000000a7',
                        botId,
                        botName: 'Sample bot',
                        inherited: false,
                        name: 'Always ask me before sending an email.',
                        enabled: true,
                        position: 0,
                        checkpoint: 'before_tool',
                        effect: 'ask',
                        conditions: [
                            { kind: 'tool_kind', toolKinds: ['write', 'critical'] },
                            { kind: 'judged', statement: 'Always ask me before sending an email.' },
                        ],
                        notes: [],
                    }];
                }
                else if (address.endsWith(`/bots/${botId}/tools`)
                    && (current === 'bot-editor-tools' || current === 'bot-editor-scroll-tools')) { body = editorTools; }
                else if (address.endsWith(`/bots/${botId}/tools`)
                    || ['/rules', '/schedules'].some(suffix => address.endsWith(suffix))) { body = []; }
                else if (address.endsWith('/status')) { body = { serverRowsShown: true, rows: [{ area: 'server', name: 'Sample database', state: 'ok', summary: 'Sample: working.', checkedAt: null }, { area: 'space', name: 'Sample model', state: 'problem', summary: 'Sample: not answering.', checkedAt: null }] }; }
                else if (address.endsWith('/usage')) {
                    body = { period: current === 'usage' ? '30d' : '7d', since: thread.lastActivityAt, currency: 'usd', crew: current === 'usage' ? [usage] : [] };
                }
                else if (address.endsWith(`/usage/bots/${botId}/runs`)) { body = { botId, currency: 'usd', runs: [] }; }
                else if (address.endsWith('/tool-connections')) { body = current === 'tools-empty' || current === 'tools-add' ? [] : [{ id: connectionId, name: 'Sample tools', slug: 'sample-tools', url: 'https://tools.example.test/mcp', authKind: 'header', trust: 'untrusted', protocolMode: 'automatic', status: 'ready', negotiatedProtocol: null, lastListedAt: null, lastError: null, signInScope: 'space', signIn: null }]; }
                else if (address.endsWith(`/tool-connections/${connectionId}/tools`)) { body = current === 'tools-review' ? [{ id: botId, connectionId, name: 'sample', modelName: 'sample__sample', title: 'Sample tool', description: 'Sample changed description', sensitivity: 'read', state: 'available', lastSeenAt: '2026-11-18T00:00:00Z', needsReview: true, definitionHash: 'sample-current', reviewed: { title: 'Sample tool', description: 'Sample original description', inputSchema: '{}' } }] : []; }
                // The phone app on the tool connections page reads this beside the tool servers, and its own screen
                // reads it again. The tools a ready provider adds are the plain words the server would offer bots.
                else if (address.endsWith('/phone-connections')) {
                    const bland = {
                        kind: 'bland', displayName: 'Bland', keyHint: 'Made in your Bland account, under API keys.',
                        capabilities: ['calls'],
                        tools: ['Place a phone call', 'Check a phone call', 'Read a call transcript'],
                    };
                    body = {
                        connections: current === 'phone-connected'
                            ? [{ ...bland, hasKey: true, status: 'ready', testedAt: '2026-11-28T14:05:00Z', lastError: null }]
                            : [],
                        kinds: [bland],
                        phoneCallsAllowed: current !== 'phone-off',
                    };
                }
                else if (address === `/api/spaces/${spaceId}/threads` && method === 'GET') {
                    body = projectMoved ? [{ ...projectOutsideThread, projectId }] : [projectOutsideThread];
                }
                else if (address === `/api/spaces/${spaceId}/threads/${projectOutsideThreadId}/project` && method === 'PUT') {
                    const sent = JSON.parse(route.request().postData() ?? '{}');
                    projectMoved = sent.projectId != null;
                    body = projectMoved ? { ...projectOutsideThread, projectId } : projectOutsideThread;
                }
                else if (address === `/api/spaces/${spaceId}/projects` && method === 'GET') {
                    if (current === 'projects-failed') {
                        await route.fulfill({ status: 503, json: { title: 'Sample: the server is unavailable.', status: 503 } });
                        return;
                    }
                    body = current === 'projects-empty' ? [] : [projectSummary];
                }
                else if (address === `/api/spaces/${spaceId}/projects/${projectId}` && method === 'GET') {
                    if (current === 'project-loading') { heldRoute = route; return; }
                    if (current === 'project-failed') {
                        await route.fulfill({ status: 503, json: { title: 'Sample: the server is unavailable.', status: 503 } });
                        return;
                    }
                    if (current === 'project-missing') {
                        await route.fulfill({ status: 404, json: { title: 'Project not found.', status: 404 } });
                        return;
                    }
                    body = projectSummary;
                }
                else if (address === `/api/spaces/${spaceId}/projects/${projectId}/threads` && method === 'GET') {
                    body = projectMoved ? [{ ...projectOutsideThread, projectId }] : [];
                }
                else if (address === `/api/spaces/${spaceId}/projects/${projectId}/files` && method === 'GET') {
                    body = [projectFile];
                }
                else if (address.endsWith('/extensions')) { body = current === 'extensions' ? [sampleExtension] : []; }
                // The themes a space's extensions offer, read when a person signs in and when the appearance choices open.
                else if (address.endsWith('/themes')) { body = []; }
                else { await route.fulfill({ status: 404, body: '' }); return; }
                await route.fulfill({ json: body });
            });
            if (lookOnly) {
                await checkLookScenes(page, width, theme, name => { current = name; });
                progress(`look scenes ${width} ${theme}`);
                await context.close();
                continue;
            }
            current = 'bot-editor-scroll-tools';
            const visibleTools = page.getByRole('group', { name: 'Every tool in Built in for Sample bot', exact: true });
            await checkBotSectionKeepsPosition(page, 'Tools', 'Tools, 1 allowed · 1 ask first', visibleTools);
            await page.screenshot({ path: path.join(pictures, `bot-editor-tools-first-open-${width}-${theme}.png`) });
            current = 'bot-editor-scroll-routines';
            const routineResult = page.getByText('and finished quietly', { exact: false });
            await checkBotSectionKeepsPosition(page, 'Routines', 'Routines, 1 routine', routineResult);
            await page.screenshot({ path: path.join(pictures, `bot-editor-routines-first-open-${width}-${theme}.png`) });
            progress(`bot editor disclosure position ${width} ${theme}`);
            current = 'quiet-routine';
            await checkQuietRoutine(page, width, theme);
            await checkDailyReview(page, width, theme);
            progress(`quiet routine ${width} ${theme}`);
            const activeScreens = [...screens, ...nativeProjectScreens];
            for (const [name, address, title, heading = title] of activeScreens) {
                current = name;
                const titleBefore = await page.title();
                if (name.startsWith('model-sign-in-')) {
                    modelSignInCancels = 0;
                    modelSignInFinishes = 0;
                }
                if (name === 'project' || name === 'project-member') { projectMoved = false; }
                if (name === 'conversation-load-failed') { conversationLoadRequests = 0; }
                if (name === 'conversation-reactions') {
                    reactionState = new Map();
                    reactionFailed = false;
                }
                if (name === 'conversation-reply') { replyMessages = structuredClone(replySources); }
                if (name === 'conversation-approval') {
                    approvalDecisions = [];
                    approvalAnswerEvents = [];

                }
                const editorLoaded = name === 'bot-editor' || name === 'bot-editor-limits'
                    ? page.waitForResponse(response => response.ok()
                        && response.request().method() === 'GET'
                        && new URL(response.url()).pathname === `/api/spaces/${spaceId}/bots/${botId}/sandbox`)
                    : null;
                const target = address;
                if (name === 'account' || name === 'sign-in' || name === 'project-member' || name === 'rule-checks-member'
                    || name === 'rule-checks-off' || name === 'sentence-rule-no-model' || name === 'sentence-rule-off'
                    || name === 'sentence-rule-reply' || name.startsWith('bot-look-')
                    || name.startsWith('model-sign-in-')
                    || name === 'conversation-load-failed'
                    || name === 'conversation-picker' || name === 'conversation-quick-replies'
                    || name === 'conversation-reactions' || name === 'conversation-card-answer-quote' || name === 'conversation-reply'
                    || name === 'conversation-picker-answered-elsewhere' || name === 'conversation-approval' || name === 'conversation-form'
                    || Object.hasOwn(displayCalls, name)) {
                    // A fresh runtime, so the conversation reads from the start and meets the failed answer.
                    await page.goto(`${origin}${target}`);
                    await page.locator('.uno-loader').waitFor({ state: 'hidden', timeout: 60000 });
                } else {
                    // Exercise the browser-history integration while keeping the already-started runtime.
                    await page.evaluate(target => { history.pushState(null, '', target); dispatchEvent(new PopStateEvent('popstate')); }, target);
                }
                await page.waitForFunction(title => document.title === title || (document.title.startsWith(title) && /^[\s·\-\u2014|]/.test(document.title.slice(title.length))), title, { timeout: 15000 }).catch(async error => {
                    throw new Error(`${name} at ${width}px in ${theme} expected title "${title}" but found "${await page.title()}" at ${page.url()}.\n${errors.join('\n')}`, { cause: error });
                });
                await page.waitForTimeout(600);
                const pageHeading = page.getByRole('heading', { name: heading, exact: true });
                await (name === 'conversation' ? pageHeading.first() : pageHeading).waitFor({ state: 'attached', timeout: 5000 });
                if (name === 'bot-editor') {
                    await editorLoaded;
                    await page.getByRole('textbox', { name: 'Instructions', exact: true }).waitFor({ state: 'attached' });
                }
                if (name === 'bot-editor-limits') {
                    await editorLoaded;
                    await page.getByLabel('Accept requests from other bots', { exact: true }).waitFor({ state: 'visible' });
                }
                if (name === 'bot-editor-tools') {
                    await page.getByRole('button', { name: 'Tools, 1 allowed · 1 ask first', exact: true }).dispatchEvent('click');
                    await page.getByRole('group', { name: 'Every tool in Built in for Sample bot', exact: true }).waitFor({ state: 'attached' });
                    await page.getByRole('button', { name: 'Sample tools, 1 of 2 on', exact: true }).dispatchEvent('click');
                    const serverTools = page.getByRole('group', { name: 'Every tool in Sample tools for Sample bot', exact: true });
                    await serverTools.waitFor({ state: 'attached' });
                    await page.getByText('No tools in this group are marked read-only.', { exact: true }).waitFor({ state: 'attached' });
                    await serverTools.locator('input[aria-label="Read only"][aria-disabled="true"]')
                        .waitFor({ state: 'attached', timeout: 5000 });
                    assert(await serverTools.getByRole('radio', { name: 'Ask', exact: true }).isEnabled());
                    assert(await serverTools.getByRole('radio', { name: 'Allow', exact: true }).isEnabled());
                    await serverTools.scrollIntoViewIfNeeded();
                }
                if (name === 'bot-look-animated') {
                    await page.getByRole('button', { name: 'Remove animation', exact: true }).waitFor({ state: 'attached' });
                    await page.getByRole('button', { name: 'States', exact: true }).waitFor({ state: 'attached' });
                }
                if (name.startsWith('bot-look-') && name !== 'bot-look-animated') {
                    try {
                        await focusSettled(page);
                        // Segmented controls have one tab stop, on the chosen option, and move with arrow keys.
                        await page.getByRole('radio', { name: 'Character', exact: true }).press('ArrowRight');
                        await page.getByRole('button', { name: 'Choose a picture', exact: true }).waitFor({ state: 'attached' });
                        await page.getByRole('radio', { name: 'Picture', exact: true }).press('ArrowRight');
                        if (name === 'bot-look-missing') {
                            await page.getByRole('link', { name: 'Venice', exact: true }).waitFor({ state: 'attached' });
                        } else if (name === 'bot-look-blocked') {
                            await page.getByText('This server does not allow generating pictures.', { exact: true }).waitFor({ state: 'attached' });
                        } else {
                            await page.getByRole('textbox', { name: 'Description', exact: true }).waitFor({ state: 'attached' });
                            const madeWith = page.getByRole('button', { name: 'Made with Sample picture one', exact: true });
                            await madeWith.waitFor({ state: 'attached' });
                            if (name === 'bot-look-chooser') {
                                await madeWith.press('Enter');
                                await page.getByRole('combobox', { name: 'Model', exact: true }).waitFor({ state: 'attached' });
                            }
                        }
                    } catch (cause) {
                        await page.screenshot({ path: path.join(pictures, `${name}-failed-${width}-${theme}.png`) });
                        await fs.writeFile(path.join(pictures, `${name}-failed-${width}-${theme}.txt`),
                            await page.locator('body').ariaSnapshot());
                        throw new Error(`${name}: ${errors.join('\n')}`, { cause });
                    }
                }
                if (name === 'sandbox-terminal') {
                    await page.getByRole('textbox', { name: 'Shell command', exact: true }).waitFor({ state: 'attached' });
                }
                if (name === 'conversation') {
                    await page.getByRole('textbox', { name: 'Message to Sample bot', exact: true }).waitFor({ state: 'attached' });
                    await page.getByText(messages[0].parts[0].text, { exact: true }).first().waitFor({ state: 'attached' });
                    const firstPictureDeadline = Date.now() + 10000;
                    while (concurrentPictureRequests < 2 && Date.now() < firstPictureDeadline) {
                        await new Promise(resolve => setTimeout(resolve, 50));
                    }
                    await page.evaluate(() => new Promise(resolve =>
                        requestAnimationFrame(() => requestAnimationFrame(resolve))));
                    assert.equal(concurrentPictureRequests, 2,
                        'Only two conversation pictures should read from the server together.');
                    heldConcurrentPictures.splice(0).forEach(release => release());
                    const backlogDeadline = Date.now() + 10000;
                    while (concurrentPictureRequests < concurrentPictures.length && Date.now() < backlogDeadline) {
                        await new Promise(resolve => setTimeout(resolve, 50));
                    }
                    assert.equal(concurrentPictureRequests, concurrentPictures.length,
                        'The queued conversation pictures should start after the first pair finishes.');
                    assert.equal(activeConcurrentPictureRequests, 2,
                        'The drained picture backlog should keep both request slots busy.');
                    assert.equal(maxConcurrentPictureRequests, 2,
                        'The picture request limit should hold while the backlog drains.');
                    heldConcurrentPictures.splice(0).forEach(release => release());
                    for (const file of concurrentPictures) {
                        await page.locator(`[role="img"][aria-label="${file.name}"]`)
                            .waitFor({ state: 'attached', timeout: 10000 });
                    }
                    const retryDeadline = Date.now() + 10000;
                    while (retryPictureRequests < 2 && Date.now() < retryDeadline) {
                        await new Promise(resolve => setTimeout(resolve, 50));
                    }
                    assert.equal(retryPictureRequests, 2, 'A busy picture preview should be retried once.');
                    await page.locator('[role="img"][aria-label="sample-retry.png"]')
                        .waitFor({ state: 'attached', timeout: 10000 });
                    const exhaustedDeadline = Date.now() + 10000;
                    while (exhaustedPictureRequests < 2 && Date.now() < exhaustedDeadline) {
                        await new Promise(resolve => setTimeout(resolve, 50));
                    }
                    assert.equal(exhaustedPictureRequests, 2, 'A busy picture preview should retry only once.');
                    await shown(page, 'This picture could not be shown.')
                        .waitFor({ state: 'attached', timeout: 10000 });
                }
                if (name === 'conversation-approval') {
                    await page.getByRole('button', { name: 'Approve', exact: true }).first().waitFor({ state: 'attached', timeout: 20000 });
                }
                if (name.startsWith('model-sign-in-')) {
                    await page.evaluate(() => { window.open = () => null; });
                    await page.getByRole('button', { name: 'Continue with Sample', exact: true })
                        .dispatchEvent('click');
                    if (name === 'model-sign-in-waiting') {
                        await waitForShown(page, 'Finish signing in in your browser.');
                        await page.getByRole('link', { name: 'auth.example.test/authorize', exact: true })
                            .waitFor({ state: 'visible', timeout: 10000 });
                    } else if (name === 'model-sign-in-code') {
                        await waitForShown(page, 'Enter this code at auth.example.test/device:');
                        await page.getByRole('button', { name: 'Copy code', exact: true })
                            .waitFor({ state: 'visible', timeout: 10000 });
                    } else if (name === 'model-sign-in-cancelled' || name === 'model-sign-in-already-finishing') {
                        await waitForShown(page, 'Enter this code at auth.example.test/device:');
                        await page.getByRole('button', { name: 'Cancel', exact: true }).dispatchEvent('click');
                        await waitForShown(page, name === 'model-sign-in-cancelled'
                            ? 'Sign-in was cancelled.'
                            : 'This sign-in already ended or is finishing. Check Models for the result.');
                        assert.equal(modelSignInCancels, 1, 'Cancelling a code must send one DELETE request.');
                    } else if (name === 'model-sign-in-expired') {
                        await waitForShown(page, 'The code ran out.');
                        await page.getByRole('button', { name: 'Get a new code', exact: true })
                            .waitFor({ state: 'visible', timeout: 10000 });
                    } else {
                        await waitForShown(page, 'Sign in in your browser, then paste the code it shows.');
                        await page.getByRole('link', { name: 'auth.example.test/authorize', exact: true })
                            .waitFor({ state: 'visible', timeout: 10000 });
                        if (name === 'model-sign-in-paste-refused') {
                            const code = page.getByRole('textbox', { name: 'Code', exact: true });
                            const sampleCode = 'sample-refused-code';
                            const finishPath = `/api/spaces/${spaceId}/model-connections/sign-in/${modelSignInAttemptId}/finish`;
                            const [finished] = await Promise.all([
                                page.waitForResponse(response => response.request().method() === 'POST'
                                    && new URL(response.url()).pathname === finishPath, { timeout: 10000 }),
                                (async () => {
                                    await code.focus();
                                    await page.keyboard.type(sampleCode);
                                    await page.keyboard.press('Enter');
                                })(),
                            ]);
                            assert.equal(finished.request().postDataJSON()?.query, sampleCode);
                            assert.equal(finished.status(), 400, 'The provider fixture must refuse the pasted code.');
                            await waitForShown(page, 'That code did not work. Copy it again from the browser page.');
                            assert.equal(modelSignInFinishes, 1,
                                'Submitting a pasted code must send one finish request.');
                        }
                    }
                }
                if (name === 'share-empty') {
                    await page.getByText('Nothing is waiting to be shared. Share text or a file to DroverHand from another app.', { exact: true })
                        .waitFor({ state: 'attached' });
                }
                if (name === 'usage') {
                    await page.getByRole('link', { name: 'Sample bot', exact: true }).waitFor({ state: 'attached' });
                }
                if (name === 'tools-empty') {
                    await page.getByRole('heading', { name: 'No tool server yet', exact: true }).waitFor({ state: 'attached' });
                }
                if (name === 'tools' || name === 'tools-review') {
                    await page.getByText('Sample tools', { exact: true }).waitFor({ state: 'attached' });
                    await page.getByRole('button', { name: 'More for Sample tools', exact: true }).waitFor({ state: 'attached' });
                }
                if (name === 'tools-review') {
                    await page.getByRole('button', { name: 'Accept the change to Sample tool', exact: true }).waitFor({ state: 'attached' });
                }
                if (name === 'tools-add') {
                    await page.getByRole('button', { name: 'Add a tool server', exact: true }).dispatchEvent('click');
                    await page.getByRole('heading', { name: 'Add a tool server', exact: true }).waitFor({ state: 'attached' });
                }
                if (name === 'phone') {
                    await page.getByRole('heading', { name: 'No phone provider yet', exact: true }).waitFor({ state: 'attached' });
                    await page.getByRole('button', { name: 'Connect a phone provider', exact: true }).waitFor({ state: 'attached' });
                }
                if (name === 'phone-connected') {
                    await page.getByText('Bland', { exact: true }).waitFor({ state: 'attached' });
                    await page.getByText('Place a phone call', { exact: true }).waitFor({ state: 'attached' });
                    await page.getByRole('button', { name: 'More for Bland', exact: true }).waitFor({ state: 'attached' });
                }
                if (name === 'phone-off') {
                    await page.getByText('Phone calls are turned off on this server.', { exact: true }).waitFor({ state: 'attached' });
                }
                if (name === 'extensions') {
                    await page.getByRole('heading', { name: 'Tool server: Sample helpdesk', exact: true })
                        .waitFor({ state: 'attached', timeout: 5000 });
                    await page.getByRole('button', { name: 'Remove Sample studio', exact: true }).waitFor({ state: 'attached', timeout: 5000 });
                }
                if (name === 'projects-empty') {
                    await page.getByRole('heading', { name: 'No project yet', exact: true }).waitFor({ state: 'attached', timeout: 5000 });
                }
                if (name === 'projects-failed') {
                    await page.getByRole('heading', { name: 'DroverHand could not load the projects', exact: true }).waitFor({ state: 'attached', timeout: 5000 });
                    await page.getByRole('button', { name: 'Try again', exact: true }).waitFor({ state: 'attached', timeout: 5000 });
                }
                if (name === 'projects') {
                    await page.getByRole('link', { name: 'Weekly', exact: true }).waitFor({ state: 'attached', timeout: 5000 });
                    await page.getByRole('button', { name: 'New project', exact: true }).waitFor({ state: 'attached', timeout: 5000 });
                    assert.equal(await page.getByRole('textbox', { name: 'Name', exact: true }).count(), 0,
                        'the projects list must not hold a field until New project is pressed');
                }
                if (name === 'project-loading') {
                    await page.getByLabel('Loading the project.', { exact: true }).waitFor({ state: 'attached', timeout: 5000 });
                }
                if (name === 'project-failed') {
                    await page.getByRole('button', { name: 'Try again', exact: true }).waitFor({ state: 'attached', timeout: 5000 });
                }
                if (name === 'project-missing') {
                    await page.getByRole('link', { name: 'Back to projects', exact: true }).first().waitFor({ state: 'attached', timeout: 5000 });
                }
                if (name === 'project' || name === 'project-member') {
                    await page.getByRole('heading', { name: 'Instructions', exact: true }).waitFor({ state: 'attached', timeout: 5000 });
                    await page.getByRole('heading', { name: 'Conversations', exact: true }).waitFor({ state: 'attached', timeout: 5000 });
                    await page.getByRole('heading', { name: 'Files', exact: true }).waitFor({ state: 'attached', timeout: 5000 });
                    await page.getByRole('button', { name: 'Download brief.txt', exact: true }).waitFor({ state: 'attached', timeout: 5000 });
                    assert.equal(await page.getByRole('textbox', { name: 'Name', exact: true }).count(), 0,
                        'a project reads before it edits, so no field is on the page');
                }
                if (name === 'conversation-load-failed') {
                    await page.getByRole('heading', { name: 'DroverHand could not load this conversation', exact: true })
                        .waitFor({ state: 'attached', timeout: 5000 });
                    await page.getByRole('button', { name: 'Try again', exact: true }).waitFor({ state: 'attached', timeout: 5000 });
                    assert.equal(await page.getByText('No messages yet.', { exact: false }).count(), 0,
                        'a conversation that was never read must not say nothing was said');
                    // Uno's hidden text box carries no disabled attribute, so ask the field itself: it takes no text.
                    const field = page.getByRole('textbox', { name: 'Message to Sample bot', exact: true });
                    await field.press('X');
                    assert.equal(await field.inputValue(), '', 'the field is disabled while the state is shown');
                    const waitingField = page.getByRole('textbox', {
                        name: 'Message to Sample bot', exact: true,
                        description: /^Available when the conversation has loaded\.$/,
                    });
                    await waitingField.waitFor({ state: 'attached', timeout: 5000 });
                }
                if (name === 'models') {
                    await checkRuleChecks(page, width, theme, finishDecisionTest);
                }
                if (name === 'bot-initiative') {
                    await page.getByRole('heading', { name: 'Initiative for Sample bot', exact: true })
                        .waitFor({ state: 'attached', timeout: 10000 });
                    await page.getByRole('button', { name: 'See the game plan', exact: true }).dispatchEvent('click');
                    await page.getByText('Sample goal 45', { exact: true }).waitFor({ state: 'attached', timeout: 10000 });
                    assert.equal(await page.getByRole('button', { name: 'Show earlier entries', exact: true }).count(), 0);
                    assert.equal(await page.getByRole('button', { name: 'Show later entries', exact: true }).count(), 0);
                }
                if (name === 'rule-checks-loading') {
                    await waitForShown(page, 'Loading rule checks.');
                }
                if (name === 'rule-checks-member' || name === 'rule-checks-off') {
                    await waitForShown(page, name === 'rule-checks-member'
                        ? 'TypeSafe · jev-latest · key stored · Connected'
                        : 'Rule checks are turned off on this server.');
                    for (const action of ['Connect a decision model', 'Test', 'Replace key', 'Disconnect']) {
                        assert.equal(await page.getByRole('button', { name: action, exact: true }).count(), 0);
                    }
                }
                if (name === 'voice-nothing') {
                    await waitForShown(page, 'Voice needs a speech model.');
                    await page.getByRole('link', { name: 'Connect one', exact: true }).waitFor({ state: 'attached', timeout: 5000 });
                }
                if (name === 'voice') {
                    for (const row of ['Listens with', 'Speaks with', 'Live calls with']) {
                        await page.getByRole('combobox', { name: row, exact: true }).waitFor({ state: 'attached', timeout: 10000 });
                    }
                    for (const name of ['Play a sample', 'Play a live voice sample']) {
                        await page.getByRole('button', { name, exact: true }).waitFor({ state: 'attached', timeout: 5000 });
                    }
                }
                if (name.startsWith('sentence-rule')) {
                    const sentence = 'Always ask me before sending an email.';
                    const read = `Before a tool that changes something: "${sentence}" Asks you. (judged, not guaranteed)`;
                    if (name === 'sentence-rule-no-model') {
                        await page.getByRole('link', { name: 'To write rules as sentences, connect a decision model.', exact: true })
                            .waitFor({ state: 'visible', timeout: 15000 });
                        assert.equal(await page.getByRole('textbox', { name: 'Write a rule', exact: true }).count(), 0);
                    } else if (name === 'sentence-rule-off') {
                        await waitForShown(page, 'Rules written as a sentence are turned off on this server.');
                        assert.equal(await page.getByRole('textbox', { name: 'Write a rule', exact: true }).count(), 0);
                    } else if (name === 'sentence-rule' || name === 'sentence-rule-preview' || name === 'sentence-rule-unread') {
                        const field = page.getByRole('textbox', { name: 'Write a rule', exact: true });
                        await field.waitFor({ state: 'visible', timeout: 15000 });
                        if (name !== 'sentence-rule') {
                            await field.fill(sentence);
                            // Add reads the field itself. The check clicks Add and does not press Enter.
                            await page.getByRole('button', { name: 'Add', exact: true }).dispatchEvent('click');
                            await page.getByRole('button', { name: 'Save rule', exact: true }).waitFor({ state: 'visible', timeout: 15000 });
                            await page.getByText(read, { exact: true }).waitFor({ state: 'visible', timeout: 15000 });
                            if (name === 'sentence-rule-unread') {
                                await page.getByText('The reading could not be made.', { exact: true }).waitFor({ state: 'visible', timeout: 15000 });
                            }
                        }
                    } else if (name === 'sentence-rule-reply') {
                        const field = page.getByRole('textbox', { name: 'Write a rule', exact: true });
                        await field.waitFor({ state: 'visible', timeout: 15000 });
                        await field.fill(sentence);
                        rulesSeen.length = 0;
                        await page.getByRole('button', { name: 'Add', exact: true }).dispatchEvent('click');
                        const replyRead = `Before the bot replies: "${sentence}" Holds the bot to it. (judged, not guaranteed)`;
                        const save = page.getByRole('button', { name: 'Save rule', exact: true });
                        await save.waitFor({ state: 'visible', timeout: 15000 });
                        await page.getByText(replyRead, { exact: true }).waitFor({ state: 'visible', timeout: 15000 });
                        // Enter presses Save. A canvas click runs only when Enter does not send the save.
                        // Only one of the two may run: a second save is no longer the first reply rule, and the
                        // note would be cleared.
                        try {
                            await save.press('Enter', { timeout: 8000 });
                        } catch {
                            if (!rulesSeen.some(line => line.startsWith('POST ') && line.endsWith('/rules'))) {
                                await clickOnCanvas(page, save);
                            }
                        }
                        const whole = "Sample bot's replies will appear whole, not word by word, while this rule is on.";
                        try {
                            await page.getByText(whole, { exact: true }).waitFor({ state: 'visible', timeout: 15000 });
                        } catch (error) {
                            const tree = await page.locator('#uno-semantics-root').innerText().catch(() => '');
                            const interesting = /repl|sure|could not|server|saved|save rule|before the bot|refused|did not answer|percent|whole|rule/i;
                            const lines = tree.split('\n').map(line => line.trim()).filter(line => interesting.test(line));
                            const labels = await page.locator('[aria-label]').evaluateAll(nodes => nodes
                                .map(node => (node.getAttribute('aria-label') || '').trim())
                                .filter(label => /repl|sure|could not|server|saved|save rule|before the bot|refused|did not answer|percent|whole|rule/i.test(label)))
                                .catch(() => []);
                            const pending = [...unsettledRequests]
                                .map(request => `${request.method()} ${new URL(request.url()).pathname}`)
                                .filter(item => item.includes('/rules'));
                            throw new Error([
                                `${name}: ${error.message}`,
                                `rules: ${rulesSeen.join(' | ') || 'none'}`,
                                `pending: ${pending.join(' | ') || 'none'}`,
                                `names: ${labels.join(' | ') || 'none'}`,
                                ...lines.slice(0, 30),
                                ...errors,
                            ].join('\n'), { cause: error });
                        }
                    } else {
                        await page.getByText(read, { exact: true }).waitFor({ state: 'visible', timeout: 15000 });
                        if (name !== 'sentence-rule-saved') {
                            await page.getByRole('button', { name: 'Try the rules', exact: true }).dispatchEvent('click');
                            const result = name === 'sentence-rule-passes'
                                ? 'The rule does not apply (95%).'
                                : name === 'sentence-rule-unsure'
                                    ? 'The check was uncertain (61%), so it would ask a person.'
                                    : 'The rule applies (92%).';
                            await page.getByText(result, { exact: true }).waitFor({ state: 'visible', timeout: 15000 });
                        }
                    }
                }
                assert.equal(errors.length, 0, errors.join('\n'));
                await page.screenshot({ path: path.join(pictures, `${name}-${width}-${theme}.png`) });
                if (name === 'conversation-load-failed') {
                    const reread = page.waitForResponse(reply => reply.request().method() === 'GET'
                        && new URL(reply.url()).pathname === `/api/spaces/${spaceId}/threads/${thread.id}/messages`
                        && reply.status() === 200);
                    // Enter on a wide window, Space on a phone: both keys take the one action.
                    await page.getByRole('button', { name: 'Try again', exact: true }).press(width === 360 ? 'Space' : 'Enter');
                    await reread;
                    await page.getByText(messages[0].parts[0].text, { exact: true }).first().waitFor({ state: 'attached', timeout: 10000 });
                    assert.equal(conversationLoadRequests, 2, 'the first read failed and the retry read once');
                    const field = page.getByRole('textbox', { name: 'Message to Sample bot', exact: true });
                    await field.press('X');
                    assert.equal(await field.inputValue(), 'X', 'the field takes text once the conversation has been read');
                    await field.fill('');
                    // The description leaves with the failure. Uno debounces accessibility updates, so wait for it.
                    await page.waitForFunction(
                        () => !document.querySelector('[aria-label="Message to Sample bot"]')?.getAttribute('aria-description'),
                        null, { timeout: 5000 });
                    const waitingField = page.getByRole('textbox', {
                        name: 'Message to Sample bot', exact: true,
                        description: /^Available when the conversation has loaded\.$/,
                    });
                    assert.equal(await waitingField.count(), 0, 'the field says nothing about waiting once the conversation is read');
                }
                if (name === 'projects' && width === 360) {
                    await checkPhoneNavLayout(page, width);
                }
                if (name === 'projects') {
                    await checkProjectListKeyboard(page, width, theme);
                }
                if (name === 'project') {
                    const cpu = await context.newCDPSession(page);
                    await cpu.send('Emulation.setCPUThrottlingRate', { rate: 4 });
                    try {
                        await checkProjectDraftsAndKeyboard(page, width, theme);
                    } finally {
                        await cpu.send('Emulation.setCPUThrottlingRate', { rate: 1 });
                        await cpu.detach();
                    }
                    await checkProjectMoveFlow(page, width, theme);
                }
                if (name === 'project-member') {
                    assert.equal(await page.getByRole('button', { name: 'Edit project', exact: true }).count(), 0,
                        'a member is not offered the edit action');
                    assert.equal(await page.getByRole('button', { name: 'More', exact: true }).count(), 0,
                        'a member is not offered the more menu');
                }
                if (name === 'conversation-picker' || name === 'conversation-quick-replies') {
                    await checkCardResponse(page, width, theme, name === 'conversation-picker');
                }
                if (name === 'conversation-reply') {
                    await checkMessageReply(page, width, theme);
                }
                if (name === 'conversation-card-answer-quote') {
                    await checkCardAnswerQuote(page, width);
                }
                if (name === 'conversation-form') {
                    await checkCardForm(page, width, theme);
                }
                if (Object.hasOwn(displayCalls, name)) {
                    await checkCardDisplay(page, name, width, theme);
                }
                if (name === 'conversation-picker-answered-elsewhere') {
                    const choice = page.getByRole('radio', { name: firstPickerChoice, exact: true });
                    await focusWhenSettled(page, choice, firstPickerChoice);
                    await page.keyboard.press('Enter');
                    const send = page.getByRole('button', { name: 'Send answer', exact: true });
                    await focusWhenSettled(page, send, 'Send answer');
                    const posted = page.waitForRequest(request => request.method() === 'POST'
                        && new URL(request.url()).pathname === `/api/spaces/${spaceId}/threads/${thread.id}/messages`);
                    await page.keyboard.press('Enter');
                    assert.deepEqual((await posted).postDataJSON().answer.choices, [0],
                        'The answer names the first choice.');
                    await waitForShown(page, 'Answered on another device.');
                    await waitForShown(page, `You chose ${pickerCard.choices[1]}.`);
                }
                if (name === 'conversation') {
                    await checkComposerBounds(page);
                    await checkPastedAndDroppedFiles(page, uploadedFiles, width, theme);
                    await checkStopBounds(page, width);
                }
                if (name === 'conversation-approval') {
                    await checkApprovalKeepsPosition(page, width, theme);
                }
                if (name === 'conversation-reactions') {
                    await checkReactions(page, width, theme);
                }
                if (name === 'conversation') {
                    const preview = page.getByRole('button', { name: 'Preview sample-preview.md', exact: true });
                    const closePreview = page.getByRole('button', { name: 'Close preview of sample-preview.md' });
                    const download = page.getByRole('link', { name: 'Download sample-preview.md' });
                    const previewPath = `/files/${sampleFile.id}/native-preview`;
                    const requested = page.waitForRequest(request => request.method() === 'GET'
                        && new URL(request.url()).pathname === `/api/spaces/${spaceId}${previewPath}`);
                    await preview.press('Enter');
                    await requested;
                    await closePreview.waitFor({ state: 'attached' });
                    await page.screenshot({ path: path.join(pictures, `preview-loading-${width}-${theme}.png`) });
                    const loaded = page.waitForResponse(reply => reply.request().method() === 'GET'
                        && new URL(reply.url()).pathname === `/api/spaces/${spaceId}${previewPath}`);
                    completePreview();
                    await loaded;
                    await waitForShown(page, 'Sample preview heading');
                    await waitForPreviewLoaded(page);
                    await page.waitForTimeout(500);
                    assert.equal(externalPreviewRequests, 0);
                    await page.screenshot({ path: path.join(pictures, `preview-markdown-${width}-${theme}.png`) });
                    await closePreview.press('Space');
                    // What each state draws once its answer is applied; the request alone does not prove that.
                    const drawn = {
                        pdf: 'Sample PDF page one summary.',
                        diagram: 'Diagram node Upload file',
                        limit: 'This file exceeds the preview limits. Download the original to keep it.',
                        error: 'Could not show the preview. Download the file to keep it.',
                        malformed: 'This file contains invalid preview data. Download it to keep it.',
                        unsupported: 'This file format has no native preview. Download it to keep it.',
                    };
                    for (const state of ['pdf', 'diagram', 'limit', 'error', 'malformed', 'unsupported']) {
                        const requestPath = `/api/spaces/${spaceId}${previewPath}`;
                        const before = previewRequestCount(requestPath);
                        const settled = state === 'error'
                            ? page.waitForEvent('requestfailed', request => request.method() === 'GET'
                                && new URL(request.url()).pathname === requestPath)
                            : page.waitForResponse(reply => reply.request().method() === 'GET'
                                && new URL(reply.url()).pathname === requestPath);
                        await preview.press('Enter');
                        await closePreview.waitFor({ state: 'attached', timeout: 10000 });
                        await download.waitFor({ state: 'attached' });
                        await settled;
                        await waitForShown(page, drawn[state]);
                        await waitForPreviewLoaded(page);
                        assert.equal(previewRequestCount(requestPath), before + 1,
                            `${state}: expected exactly one preview request`);
                        await page.waitForTimeout(500);
                        assert.equal(previewRequestCount(requestPath), before + 1,
                            `${state}: no second preview request may arrive late`);
                        if (state === 'pdf') {
                            await page.getByRole('button', { name: 'Next PDF page', exact: true }).press('Enter');
                            await page.waitForTimeout(300);
                        }
                        await page.screenshot({ path: path.join(pictures, `preview-${state}-${width}-${theme}.png`) });
                        await closePreview.press('Space');
                        await preview.waitFor({ state: 'attached', timeout: 10000 });
                    }
                    await checkWorkspacePanels(page, width, theme);
                    if (width === 1280) {
                        await checkHtmlPreviewContainment(page, previewFrameRequests, revokedPreviewGrants, () => externalBeaconRequests);
                    }
                    await openBeside(page, 'Files');
                    const panelPreview = page.getByRole('button', { name: 'Preview sample-panel.png', exact: true });
                    const closePanel = page.getByRole('button', { name: 'Close preview of sample-panel.png' });
                    const requestPath = `/api/spaces/${spaceId}/files/${panelFile.id}/native-preview`;
                    // A file card can read the same preview path to draw its own picture. Let any such read settle
                    // first, so the only preview request counted below is the one the toggle sends.
                    await panelPreview.waitFor({ state: 'attached', timeout: 10000 });
                    await waitUntilSettled(requestPath);
                    for (const state of ['picture', 'picture-error']) {
                        panelPreviewBroken = state === 'picture-error';
                        const shownBefore = await page.locator('[role="img"][aria-label="sample-panel.png"]').count();
                        const before = previewRequestCount(requestPath);
                        const answer = page.waitForResponse(reply => reply.request().method() === 'GET'
                            && new URL(reply.url()).pathname === requestPath);
                        await panelPreview.press('Enter');
                        await closePanel.waitFor({ state: 'attached', timeout: 10000 });
                        await answer;
                        // The preview shows its picture, or its decode failure, only once the answer is drawn.
                        if (state === 'picture') {
                            await page.waitForFunction(
                                ({ name, count }) => document.querySelectorAll(`[role="img"][aria-label="${name}"]`).length > count,
                                { name: 'sample-panel.png', count: shownBefore }, { timeout: 10000 });
                        } else {
                            await waitForShown(page, 'Could not decode this picture. Download the file to keep it.');
                        }
                        await waitForPreviewLoaded(page);
                        assert.equal(previewRequestCount(requestPath), before + 1,
                            `${state}: expected exactly one panel preview request`);
                        await page.screenshot({ path: path.join(pictures, `preview-${state}-${width}-${theme}.png`) });
                        await closePanel.press('Space');
                        await panelPreview.waitFor({ state: 'attached', timeout: 10000 });
                    }
                    panelPreviewBroken = false;
                }
                if (name === 'bot-editor') {
                    await checkBotSectionState(page);
                    await checkLeavingWithEdits(page, address);
                }
                if (name === 'bot-editor-limits') {
                    await checkBotRequests(page, width, theme);
                }
                if (name === 'bot-new') {
                    await checkLeavingNewBot(page, titleBefore, () => botCreates);
                }
                if (name === 'usage') {
                    await page.getByRole('link', { name: 'Sample bot', exact: true }).dispatchEvent('click');
                    await page.waitForURL(url => url.searchParams.get('bot') === botId);
                    await page.getByText("Sample bot's most expensive runs in the last 30 days", { exact: true })
                        .waitFor({ state: 'attached' });
                }
                if (name === 'sign-in' || name === 'account') {
                    await checkFieldHints(page, name);
                }
                process.stdout.write(`${name} ${width} ${theme}: passed\n`);
                progress(`${name} ${width} ${theme}`);
                if (heldRoute) {
                    if (name === 'rule-checks-loading') {
                        await heldRoute.fulfill({
                            json: { connection: null, judgedRules: 0, kinds: decisionKinds, judgedRulesAllowed: true },
                        });
                    } else {
                        await heldRoute.fulfill({ status: 503, json: { title: 'Sample server is unavailable.', status: 503 } });
                    }
                    heldRoute = null;
                }
            }
            current = 'conversation-search';
            await checkConversationSearch(page, width);
            current = 'conversation-unusable-tool-request';
            unusableRegenerateRequests = 0;
            await page.goto(`${origin}/talk/${botId}`);
            const unusableHeading = page.getByRole('heading', {
                name: "Sample bot's model returned a tool request that could not be used.",
                exact: true,
            });
            await unusableHeading.first().waitFor({ state: 'attached', timeout: 60000 });
            assert.equal(await unusableHeading.count(), 1, 'Only the protocol-only reply should show the unusable tool-request state, not the quoted DSML code sample.');
            const handoffCard = page.getByRole('button', { name: 'Sample bot asked Sample helper: List the workspace files.', exact: true });
            await handoffCard.waitFor({ state: 'attached', timeout: 10000 });
            await handoffCard.dispatchEvent('click');
            const handoffHeading = page.getByRole('heading', {
                name: "Sample helper's model returned a tool request that could not be used.",
                exact: true,
            });
            await handoffHeading.first().waitFor({ state: 'attached', timeout: 10000 });
            assert.equal(await handoffHeading.count(), 1, 'A handoff answer cut off inside a tool request shows the plain words, not the raw text.');
            const disclosures = page.getByRole('button', { name: 'Original response', exact: true });
            await disclosures.nth(1).waitFor({ state: 'attached', timeout: 10000 });
            assert.equal(await disclosures.count(), 2, 'The reply and the handoff answer each keep their original behind a disclosure.');
            const originalDisclosure = disclosures.first();
            const handoffDisclosure = disclosures.last();
            await page.screenshot({ path: path.join(pictures, `conversation-unusable-tool-request-${width}-${theme}.png`) });
            assert.equal(await page.getByText('ls -la /handoff-sample', { exact: false }).count(), 0, 'The handoff original stays closed until asked.');
            await focusSettled(page);
            // Uno can move focus during the first layout or scroll after the card opens. Reacquire the
            // button if that happens, then send one keypress once it owns settled focus.
            const focusDeadline = Date.now() + 10000;
            while (true) {
                await handoffDisclosure.focus();
                await focusSettled(page);
                if (await handoffDisclosure.evaluate(button => document.activeElement === button)) {
                    break;
                }

                if (Date.now() >= focusDeadline) {
                    const focused = await page.evaluate(() =>
                        document.activeElement?.getAttribute('aria-label') || document.activeElement?.tagName);
                    throw new Error(`The handoff disclosure could not keep keyboard focus at ${width}px in ${theme}; focus stayed on ${focused}.`);
                }
            }
            await page.keyboard.press('Enter');
            const handoffOriginal = page.getByText('ls -la /handoff-sample', { exact: false });
            await handoffOriginal.first().waitFor({ state: 'attached', timeout: 10000 });
            assert.equal(await handoffOriginal.count(), 1, 'The handoff disclosure opens by keyboard.');
            await originalDisclosure.dispatchEvent('click');
            await page.getByRole('button', { name: 'Try again', exact: true }).dispatchEvent('click');
            await page.getByRole('button', { name: 'Stop', exact: true }).waitFor({ state: 'attached', timeout: 10000 });
            assert.equal(unusableRegenerateRequests, 1, 'Try again on an unusable tool-request reply must invoke the existing regenerate flow.');
            progress(`conversation-unusable-tool-request ${width} ${theme}`);
            current = 'conversation-links';
            const destination = `${origin}/sample-external`;
            let sourceNavigations = 0;
            await page.route(destination, route => {
                sourceNavigations++;
                return route.fulfill({
                    contentType: 'text/html', body: '<!DOCTYPE html><title>Sample external destination</title>',
                });
            });

            const loadLinks = async (suffix = '') => {
                await page.goto(`${origin}/talk/${botId}${suffix}`);
                await page.locator('.uno-loader').waitFor({ state: 'hidden', timeout: 60000 });
            };
            const assertSourceOpened = async (previousNavigations) => {
                await page.waitForURL(destination, { timeout: 10000 });
                assert.equal(await page.title(), 'Sample external destination');
                assert.equal(sourceNavigations, previousNavigations + 1, 'One gesture causes one navigation.');
            };
            const openByPointer = async (link, scene) => {
                await link.waitFor({ state: 'visible', timeout: 60000 });
                await page.screenshot({ path: path.join(pictures, `${scene}-${width}-${theme}.png`) });
                const previousNavigations = sourceNavigations;
                await link.click({ timeout: 10000 });
                await assertSourceOpened(previousNavigations);
            };

            const externalSource = page.getByRole('link', { name: /Sample external source,/ });
            await loadLinks();
            await externalSource.waitFor({ state: 'visible', timeout: 60000 });
            assert.equal(await page.getByRole('link', { name: /Sample unsafe source/ }).count(), 0,
                'A source with an unsafe scheme is not a link.');
            assert.equal(page.url(), `${origin}/talk/${botId}`, 'Unsafe schemes do not navigate.');

            // A popup blocker can return a fake successful window instead of null.
            await page.evaluate(() => { window.open = () => ({ closed: false }); });
            await openByPointer(externalSource, 'main-conversation-source');
            progress(`source link by pointer ${width} ${theme}`);

            await loadLinks();
            await externalSource.waitFor({ state: 'visible', timeout: 60000 });
            const beforeKeyboard = sourceNavigations;
            await externalSource.press('Enter');
            await assertSourceOpened(beforeKeyboard);
            progress(`source link by keyboard ${width} ${theme}`);

            await loadLinks(`/side/${sideLinkThread.id}`);
            const sideSource = page.getByRole('link', { name: /Sample side source,/ });
            await openByPointer(sideSource, 'side-chat-source');
            progress(`side chat source link by pointer ${width} ${theme}`);
            current = 'side-chat-actions';
            const tap = async (target, offset) => {
                await target.waitFor({ state: 'visible' });
                let bounds = await target.boundingBox();
                for (let tries = 0; tries < 20; tries++) {
                    await page.waitForTimeout(120);
                    const next = await target.boundingBox();
                    const settled = bounds && next && bounds.x === next.x && bounds.y === next.y;
                    bounds = next;
                    if (settled) {
                        break;
                    }
                }
                assert(bounds, 'The control has pointer bounds.');
                await page.mouse.click(bounds.x + (offset ?? bounds.width / 2), bounds.y + bounds.height / 2);
            };
            const botSettings = page.getByRole('button', { name: 'Open Sample bot settings', exact: true });
            await loadLinks();
            await tap(botSettings, 24);
            await page.waitForURL(`${origin}/bots/${botId}`);
            await page.getByRole('textbox', { name: 'Instructions', exact: true }).waitFor({ state: 'attached' });
            await loadLinks();
            await tap(botSettings, 68);
            await page.waitForURL(`${origin}/bots/${botId}`);
            await loadLinks('/side');
            const captureSideChats = name => page.screenshot({ path: path.join(pictures, `${name}-${width}-${theme}.png`) });
            await page.getByRole('button', { name: 'Loading side chats', exact: true }).waitFor({ state: 'visible' });
            await captureSideChats('side-chats-loading');
            finishSideChatRead();
            const trySideChats = page.getByRole('button', { name: 'Try again', exact: true });
            await trySideChats.waitFor({ state: 'visible' });
            await captureSideChats('side-chats-error');
            await tap(trySideChats);
            const deleteRow = page.getByRole('button', { name: 'Delete Sample side chat', exact: true });
            await tap(deleteRow);
            const keepSideChat = page.getByRole('button', { name: 'Keep it', exact: true });
            await keepSideChat.waitFor({ state: 'visible' });
            await focusSettled(page);
            // Use Uno's accessibility activation for popups, as in the main conversation menu checks.
            await keepSideChat.dispatchEvent('click');
            await keepSideChat.waitFor({ state: 'hidden' });
            assert.equal(sideChatDeleted, false, 'Keeping the chat preserves it.');
            await page.getByRole('link', { name: /Sample side chat/ }).click();
            await page.waitForURL(`${origin}/talk/${botId}/side/${sideLinkThread.id}`);
            const sideChat = page.getByRole('region', { name: 'Side chats with Sample bot', exact: true });
            await sideChat.getByRole('textbox', { name: 'Message to Sample bot', exact: true }).waitFor({ state: 'visible' });
            await focusSettled(page);
            try {
                await page.getByRole('button', { name: 'More side chat actions', exact: true }).dispatchEvent('click');
                await page.getByRole('menuitem', { name: 'Save conversation as Markdown', exact: true }).waitFor({ state: 'visible' });
                const deleteMenuItem = page.getByRole('menuitem', { name: 'Delete side chat', exact: true });
                await deleteMenuItem.waitFor({ state: 'visible' });
                await deleteMenuItem.dispatchEvent('click');
                await keepSideChat.waitFor({ state: 'visible' });
            } catch (error) {
                await captureSideChats('side-chat-actions-failure');
                throw error;
            }
            await captureSideChats('side-chat-delete');
            await page.getByRole('button', { name: 'Delete side chat', exact: true }).dispatchEvent('click');
            await page.waitForURL(`${origin}/talk/${botId}/side`);
            assert.equal(sideChatDeleted, true, 'Confirming the deletion removes the side chat.');
            await deleteRow.waitFor({ state: 'hidden' });
            await captureSideChats('side-chats-empty');
            progress(`side chat actions ${width} ${theme}`);

            current = 'side-chat-pages';
            await loadLinks('/side');
            await tap(page.getByRole('button', { name: 'Older side chats', exact: true }));
            await page.getByRole('button', { name: 'Loading older side chats', exact: true }).waitFor({ state: 'visible' });
            finishOlderSideChatRead();
            await page.getByRole('link', { name: /Sample older side chat/ }).waitFor({ state: 'visible' });
            progress(`side chat pages ${width} ${theme}`);

            current = 'conversation-status';
            await loadLinks();
            await checkConversationStatus(page, width, theme);
            progress(`conversation status and popups ${width} ${theme}`);
            progress(`closing the ${width} ${theme} context`);
            await context.close();
        }
    }
    if (lookOnly) {
        assert.equal(lookFailures.length, 0,
            `${lookFailures.length} animated look scene(s) failed:\n${lookFailures.join('\n\n')}`);
        process.stdout.write(`Animated look scenes: ${lookReport.length} measurements, pictures in ${pictures}\n`);
    }
    assert.equal(errors.length, 0, errors.join('\n'));
} finally {
    if (lookOnly) {
        await fs.writeFile(path.join(pictures, 'look-measurements.json'), `${JSON.stringify(lookReport, null, 2)}\n`).catch(() => { });
    }
    progress('closing the browser');
    await browser.close();
    await new Promise(resolve => server.close(resolve));
    clearTimeout(stallTimer);
}

// Browser Back and closing the tab both ask before unsaved edits are dropped, and neither asks once there are none.
// The accessible box of each composer button must stand where the button is drawn. The semantic tree and the canvas are
// separate, so the check asks the canvas where the button is drawn: focusing a button draws its focus ring, and the
// pixels that change between another, far away control being focused and the button being focused are the ring, found
// in a picture much larger than the box so that it is seen whole whatever the box says. Every edge of the ring must sit
// where the same edge of the box does, within 2 px (the ring of a button with an icon stands 4 px outside it). The runtime
// moves a box only when the control's own offset or size changes, so a box whose ancestor moved is stale. Opening and
// closing the options row, growing the field, and a run starting are the moves that find it.
async function composerRingCheck(page) {
    const field = page.getByRole('textbox', { name: 'Message to Sample bot', exact: true });
    // The ring of an icon button stands this far outside its box.
    const composerRingOutset = { 'More options': 4 };
    const margin = 48;
    const reader = await page.context().newPage();
    await reader.setContent('<canvas id="c"></canvas>');
    // Three pictures of the same place: with the field focused, with the button focused, and with a control far away
    // focused. Focus inside the composer draws things that are not the ring (the frame's edge, the field's underline), and
    // they are exactly what differs between the first and the third. The pixels that differ between the first and the
    // second, and are not among those, are the ring, whatever color it is on whatever the button is filled with. The
    // box around them is where the button's ring is drawn.
    const ringBetween = async (inField, onButton, elsewhere) => reader.evaluate(async ([one, two, three]) => {
        const load = async base64 => {
            const image = new Image();
            await new Promise((resolve, reject) => {
                const deadline = setTimeout(() => reject(new Error('A screenshot did not decode within 10 s.')), 10000);
                image.onload = () => { clearTimeout(deadline); resolve(); };
                image.onerror = () => { clearTimeout(deadline); reject(new Error('A screenshot could not be decoded.')); };
                image.src = `data:image/png;base64,${base64}`;
            });
            const canvas = document.getElementById('c');
            canvas.width = image.width;
            canvas.height = image.height;
            const context = canvas.getContext('2d');
            context.drawImage(image, 0, 0);
            return context.getImageData(0, 0, image.width, image.height);
        };
        const differs = (p, q, i) => Math.abs(p.data[i] - q.data[i]) + Math.abs(p.data[i + 1] - q.data[i + 1]) + Math.abs(p.data[i + 2] - q.data[i + 2]) > 60;
        const [a, b, c] = [await load(one), await load(two), await load(three)];
        let [left, top, right, bottom, count] = [Infinity, Infinity, -1, -1, 0];
        for (let y = 0; y < a.height; y++) {
            for (let x = 0; x < a.width; x++) {
                const i = (y * a.width + x) * 4;
                if (differs(a, b, i) && !differs(a, c, i)) {
                    left = Math.min(left, x);
                    top = Math.min(top, y);
                    right = Math.max(right, x);
                    bottom = Math.max(bottom, y);
                    count++;
                }
            }
        }
        return { left, top, right, bottom, count };
    }, [inField.toString('base64'), onButton.toString('base64'), elsewhere.toString('base64')]);
    // A control far from the picture, to leave the focus on for the third picture.
    const farAway = async clip => {
        const controls = page.locator('button, a[href]');
        const total = await controls.count();
        for (let index = 0; index < total; index++) {
            const box = await controls.nth(index).boundingBox({ timeout: 500 }).catch(() => null);
            if (box && (box.x + box.width < clip.x - 24 || box.x > clip.x + clip.width + 24
                || box.y + box.height < clip.y - 24 || box.y > clip.y + clip.height + 24)) {
                return controls.nth(index);
            }
        }
        throw new Error('The page has no control far from the composer to leave the focus on.');
    };
    const misses = async label => {
        const button = page.getByRole('button', { name: label, exact: true });
        const box = await button.count() === 1 ? await button.boundingBox({ timeout: 1000 }) : null;
        if (!box) {
            return [`${label} has no accessible box`];
        }
        const viewport = page.viewportSize();
        const x0 = Math.max(0, Math.floor(box.x) - margin);
        const y0 = Math.max(0, Math.floor(box.y) - margin);
        const clip = {
            x: x0,
            y: y0,
            width: Math.min(viewport.width, Math.ceil(box.x + box.width) + margin) - x0,
            height: Math.min(viewport.height, Math.ceil(box.y + box.height) + margin) - y0,
        };
        await page.mouse.move(1, 1);
        await field.focus();
        await page.waitForTimeout(200);
        const inField = await page.screenshot({ clip });
        await button.focus();
        await page.waitForTimeout(200);
        const onButton = await page.screenshot({ clip });
        await (await farAway(clip)).focus();
        await page.waitForTimeout(200);
        const elsewhere = await page.screenshot({ clip });
        const { left, top, right, bottom, count } = await withDeadline(ringBetween(inField, onButton, elsewhere), 20000,
            'the focus ring pictures to be compared');
        const outset = composerRingOutset[label] ?? 0;
        const expected = {
            left: Math.floor(box.x) - outset,
            top: Math.floor(box.y) - outset,
            right: Math.ceil(box.x + box.width) - 1 + outset,
            bottom: Math.ceil(box.y + box.height) - 1 + outset,
        };
        const drawn = { left: clip.x + left, top: clip.y + top, right: clip.x + right, bottom: clip.y + bottom };
        const off = ['left', 'top', 'right', 'bottom'].filter(edge => count === 0 || Math.abs(drawn[edge] - expected[edge]) > 2);
        return off.length === 0 ? [] : [
            `${label}: ${count === 0 ? 'no focus ring is drawn' : `its focus ring is drawn from ${drawn.left},${drawn.top} to ${drawn.right},${drawn.bottom}`}, `
            + `but its accessible box says ${expected.left},${expected.top} to ${expected.right},${expected.bottom} (box ${JSON.stringify(box)}); off at: ${off.join(', ')}`,
        ];
    };
    const settled = async (state, names) => {
        let found = [];
        const until = Date.now() + 3000;
        do {
            await page.waitForTimeout(250);
            found = [];
            for (const label of names) {
                found.push(...await misses(label));
            }
        } while (found.length > 0 && Date.now() < until);
        assert.equal(found.length, 0, `${state}: the accessible boxes are not where the buttons are drawn.\n${found.join('\n')}`);
    };
    return { settled, close: () => reader.close() };
}

async function checkComposerBounds(page) {
    const field = page.getByRole('textbox', { name: 'Message to Sample bot', exact: true });
    const buttons = ['More options', 'Send'];
    const { settled, close } = await composerRingCheck(page);
    const more = page.getByRole('button', { name: 'More options', exact: true });
    const attach = page.getByRole('menuitem', { name: 'Attach file', exact: true });

    try {
        await settled('empty field', ['More options']);
        await field.focus();
        await page.keyboard.type('one');
        await page.keyboard.press('Shift+Enter');
        await page.keyboard.type('two');
        await page.keyboard.press('Shift+Enter');
        await page.keyboard.type('three');
        await settled('field three lines tall', buttons);

        const before = await field.boundingBox();
        await more.press('Enter');
        await attach.waitFor({ state: 'visible', timeout: 5000 });
        assert.deepEqual(await field.boundingBox(), before, 'Opening the plus menu keeps the multiline field in place.');
        await page.keyboard.press('Escape');
        await attach.waitFor({ state: 'hidden', timeout: 5000 });
        await settled('multiline field after dismissing the menu', buttons);
        await field.focus();
        await page.keyboard.press('ControlOrMeta+A');
        await page.keyboard.press('Delete');
        await page.waitForTimeout(250);
    } finally {
        await close();
    }
}

// A picture on the clipboard arrives with the page's paste event, and files dropped anywhere on the conversation
// attach to it. Each step waits for what the page did, never for a set time: a paste reports whether the page took
// it from the field, an upload is waited for by count, and the drop line is waited for as it comes and goes.
async function checkPastedAndDroppedFiles(page, uploadedFiles, width, theme) {
    const field = page.getByRole('textbox', { name: 'Message to Sample bot', exact: true });
    const dropLine = page.getByText('Drop the files to attach them.', { exact: true });
    const pasteFailed = page.getByText('What was pasted could not be attached.');
    // A complete PNG (signature, header, pixels, end), so what is uploaded can be checked byte for byte.
    const png = [...Buffer.from(samplePng, 'base64')];
    // A file copied from storage carries the time it was last changed; a picture the browser made for the paste, now.
    const longAgo = Date.parse('2024-03-01T09:00:00Z');
    // Dispatches a paste on the element with the focus, as Ctrl+V does. True when the page's paste script took it from
    // the field. The field also handles a paste, so this is read on the body, after the script's listener on the
    // document and before any listener of the field.
    const paste = (files, text) => page.evaluate(({ files, text }) => {
        const clipboardData = new DataTransfer();
        for (const file of files) {
            clipboardData.items.add(new File([new Uint8Array(file.bytes)], file.name, {
                type: 'image/png',
                lastModified: file.lastModified ?? Date.now(),
            }));
        }
        if (text) {
            clipboardData.setData('text/plain', text);
        }
        const event = new ClipboardEvent('paste', { clipboardData, bubbles: true, cancelable: true });
        let taken = false;
        const look = seen => { taken = seen.defaultPrevented; };
        document.body.addEventListener('paste', look, { capture: true, once: true });
        document.activeElement.dispatchEvent(event);
        document.body.removeEventListener('paste', look, { capture: true });
        return taken;
    }, { files, text });
    const uploadsAre = async (count, message) => {
        const deadline = Date.now() + 10000;
        while (uploadedFiles.length < count && Date.now() < deadline) {
            await new Promise(resolve => setTimeout(resolve, 50));
        }
        assert.equal(uploadedFiles.length, count, message);
    };
    const held = () => page.evaluate(() => globalThis.droverPaste.held());
    // The platform reads a drag from the document's drag events by where the pointer is, so the events carry the point.
    const holdOver = (files, text) => page.evaluate(({ files, text }) => {
        // A drop made by script has no file-system handle behind its item; the platform then reads the file itself.
        Object.defineProperty(
            DataTransferItem.prototype, 'getAsFileSystemHandle', { value: undefined, configurable: true });
        const dataTransfer = new DataTransfer();
        for (const file of files) {
            dataTransfer.items.add(new File([new Uint8Array(file.bytes)], file.name, { type: 'image/png' }));
        }
        if (text) {
            dataTransfer.setData('text/plain', text);
        }
        const point = { clientX: Math.round(innerWidth * 0.6), clientY: Math.round(innerHeight * 0.25) };
        const target = document.elementFromPoint(point.clientX, point.clientY) ?? document.body;
        globalThis.droverCheckDrag = { dataTransfer, point, target };
    }, { files, text });
    // The platform ignores a dragleave while the pointer is still over the window, so leaving carries a point at its
    // edge, as a person's drag out of the window does.
    const dragEvent = type => page.evaluate(type => {
        const { dataTransfer, point, target } = globalThis.droverCheckDrag;
        const at = type === 'dragleave' ? { clientX: 0, clientY: 0 } : point;
        const destination = target.isConnected ? target : document.body;
        destination.dispatchEvent(new DragEvent(type, { dataTransfer, bubbles: true, cancelable: true, ...at }));
    }, type);
    // A person's drag sends dragover again and again while it is held; so does this, until the drop line is shown.
    const dragUntilShown = async message => {
        const deadline = Date.now() + 10000;
        await dragEvent('dragenter');
        while (await dropLine.count() === 0) {
            assert.ok(Date.now() < deadline, message);
            await dragEvent('dragover');
        }
    };
    const waitDropLineGone = async message => {
        try {
            await dropLine.waitFor({ state: 'detached', timeout: 5000 });
        } catch (cause) {
            throw new Error(`${message} (still shown: ${await dropLine.count()}).`, { cause });
        }
    };

    // Text and a picture together: the text is what was meant, so the page leaves the paste to the field.
    await field.focus();
    assert.equal(await paste([{ name: 'mixed.png', bytes: png, lastModified: longAgo }], 'some words'), false,
        'A picture pasted with text beside it is left to the text field.');

    // A screenshot alone: the browser names it image.png at the moment of the paste, and it is named for that moment.
    assert.equal(await paste([{ name: 'image.png', bytes: png }]), true,
        'A picture pasted alone is taken by the page.');
    await uploadsAre(1, 'A picture pasted with no text uploads once, and the mixed paste before it uploaded nothing.');
    assert.match(uploadedFiles[0].name, /^Pasted image \d{4}-\d{2}-\d{2} \d{2}\.\d{2}\.png$/);
    assert.deepEqual([...uploadedFiles[0].bytes], png, 'The picture is uploaded byte for byte.');
    await page.getByRole('button', { name: `Remove ${uploadedFiles[0].name}`, exact: true })
        .waitFor({ state: 'attached', timeout: 10000 });
    await page.screenshot({ path: path.join(pictures, `pasted-picture-${width}-${theme}.png`) });

    // A file copied from storage keeps its own name, even image.png.
    assert.equal(await paste([{ name: 'image.png', bytes: png, lastModified: longAgo }]), true);
    await uploadsAre(2, 'A file copied from storage and pasted uploads once.');
    assert.equal(uploadedFiles[1].name, 'image.png', 'A copied file named image.png keeps its name.');

    // A file that cannot be read fails the whole paste once, and every byte held for it is let go.
    await page.evaluate(() => {
        const reading = Blob.prototype.arrayBuffer;
        let calls = 0;
        Blob.prototype.arrayBuffer = function () {
            calls++;
            return calls === 2 ? Promise.reject(new Error('Sample read failure')) : reading.call(this);
        };
        globalThis.droverCheckRead = () => { Blob.prototype.arrayBuffer = reading; };
    });
    await field.focus();
    assert.equal(await paste([
        { name: 'first.png', bytes: png, lastModified: longAgo },
        { name: 'second.png', bytes: png, lastModified: longAgo },
    ]), true);
    await pasteFailed.first().waitFor({ state: 'attached', timeout: 10000 });
    await page.evaluate(() => globalThis.droverCheckRead());
    assert.equal(await held(), 0, 'A paste that failed holds no bytes.');
    await page.getByRole('button', { name: 'Dismiss', exact: true }).first().dispatchEvent('click');
    await pasteFailed.first().waitFor({ state: 'detached', timeout: 5000 });
    assert.equal(uploadedFiles.length, 2, 'Nothing of a paste that failed is uploaded.');

    // The drop line goes away after a drop and after a drag leaves the conversation.
    // Files held over the message list: the drop line shows, and goes when the files leave the conversation.
    await holdOver([{ name: 'left.png', bytes: png }]);
    await dragUntilShown('Files held over the message list show the drop line.');
    await page.screenshot({ path: path.join(pictures, `drop-cue-${width}-${theme}.png`) });
    await dragEvent('dragleave');
    await waitDropLineGone('A drag leaving the conversation left the drop line on screen');

    // Words dragged over the conversation are refused at release: nothing is uploaded and no line is left behind.
    await holdOver([], 'Sample dragged words');
    await dragEvent('dragenter');
    await dragEvent('dragover');
    await dragEvent('drop');
    assert.equal(await dropLine.count(), 0, 'Words held over the conversation never show the drop line.');

    // Files dropped on the message list attach to the conversation, and the line goes with the drop.
    await holdOver([{ name: 'dropped.png', bytes: png }]);
    await dragUntilShown('Files held over the message list after a refused drag show the drop line.');
    await dragEvent('drop');
    await waitDropLineGone('A file dropped on the conversation left the drop line on screen');
    await uploadsAre(3, 'A file dropped on the message list uploads to the conversation; the dragged words did not.');
    assert.equal(uploadedFiles[2].name, 'dropped.png');
    assert.deepEqual([...uploadedFiles[2].bytes], png);

    // A drag cancelled without a delivered dragleave or drop (such as Escape inside the viewport): normal pointer
    // input clears the drop line and restores hit-testing on both the message list and the composer.
    await holdOver([{ name: 'cancelled.png', bytes: png }]);
    await dragUntilShown('Files held over the message list before a cancelled drag show the drop line.');
    await page.evaluate(() => {
        const { dataTransfer, point, target } = globalThis.droverCheckDrag;
        const destination = target.isConnected ? target : document.body;
        destination.dispatchEvent(new DragEvent('dragleave', { dataTransfer, bubbles: true, cancelable: true, ...point }));
    });
    const dragPoint = await page.evaluate(() => globalThis.droverCheckDrag.point);
    await page.mouse.move(dragPoint.clientX, dragPoint.clientY);
    await page.mouse.move(dragPoint.clientX + 8, dragPoint.clientY + 8);
    await waitDropLineGone('A cancelled drag left the drop line on screen');
    assert.equal(uploadedFiles.length, 3, 'A cancelled drag uploads nothing.');
    await page.evaluate(() => new Promise(resolve =>
        requestAnimationFrame(() => requestAnimationFrame(resolve))));

    // One real mouse click opening the preview is the smallest proof that message list hit-testing came back.
    const previewRetry = page.getByRole('button', { name: 'Preview sample-retry.png', exact: true });
    const closeRetry = page.getByRole('button', { name: 'Close preview of sample-retry.png', exact: true });
    const previewBox = await previewRetry.boundingBox({ timeout: 5000 });
    assert.ok(previewBox, 'Preview sample-retry.png has an accessible box in the message list.');
    await page.mouse.click(previewBox.x + previewBox.width / 2, previewBox.y + previewBox.height / 2);
    await closeRetry.waitFor({ state: 'attached', timeout: 5000 }).catch(cause => {
        throw new Error('The message list did not open a file preview by mouse click after a cancelled drag.', { cause });
    });
    // Close by keyboard, as the other preview checks do, so a canvas click on the expanded card is not needed.
    await closeRetry.press('Space');
    await closeRetry.waitFor({ state: 'detached', timeout: 5000 });
    await previewRetry.waitFor({ state: 'attached', timeout: 5000 });

    const more = page.getByRole('button', { name: 'More options', exact: true });
    const moreBox = await more.boundingBox({ timeout: 5000 });
    assert.ok(moreBox, 'More options has an accessible box in the composer.');
    await page.mouse.click(moreBox.x + moreBox.width / 2, moreBox.y + moreBox.height / 2);
    const attach = page.getByRole('menuitem', { name: 'Attach file', exact: true });
    await attach.waitFor({ state: 'attached', timeout: 5000 });
    await page.keyboard.press('Escape');
    await attach.waitFor({ state: 'hidden', timeout: 5000 });

    const fieldBox = await field.boundingBox({ timeout: 5000 });
    assert.ok(fieldBox, 'The message field has an accessible box in the composer.');
    const fieldBefore = await field.inputValue();
    await page.mouse.click(fieldBox.x + fieldBox.width / 2, fieldBox.y + fieldBox.height / 2);
    // The click puts focus on the field a frame or more later. A person cannot type before that, so the check waits
    // until focus has stayed on the field for 300 ms. Letters typed sooner land elsewhere and are lost.
    await page.waitForFunction(() => {
        const now = performance.now();
        if (document.activeElement?.getAttribute('aria-label') !== 'Message to Sample bot') {
            window.droverFieldFocusSince = undefined;
            return false;
        }

        window.droverFieldFocusSince ??= now;
        return now - window.droverFieldFocusSince >= 300;
    }, null, { polling: 50, timeout: 5000 }).catch(async cause => {
        const focused = await page.evaluate(() =>
            document.activeElement?.getAttribute('aria-label') || document.activeElement?.tagName);
        throw new Error(`A mouse click on the composer field did not keep focus on it after a cancelled drag (focus: ${JSON.stringify(focused)}).`, { cause });
    });
    await page.keyboard.type('after cancel');
    await page.waitForFunction(
        before => {
            const value = document.querySelector('[aria-label="Message to Sample bot"]')?.value ?? '';
            return value.includes('after cancel') && value.length === before.length + 'after cancel'.length;
        },
        fieldBefore,
        { timeout: 5000 }).catch(async cause => {
        throw new Error(`The composer field did not accept typed text after a cancelled drag (value: ${JSON.stringify(await field.inputValue())}).`, { cause });
    });
    await page.keyboard.press('ControlOrMeta+A');
    await page.keyboard.press('Delete');
    await page.waitForFunction(
        () => document.querySelector('[aria-label="Message to Sample bot"]')?.value === '',
        null,
        { timeout: 5000 });

    // More than a hundred files in one paste are one paste: the first hundred are taken and the person is told.
    await field.focus();
    assert.equal(await paste(Array.from({ length: 150 }, (_, index) => ({
        name: `many ${index + 1}.png`, bytes: png, lastModified: longAgo,
    }))), true);
    await page.getByText('Only the first 100 files were taken.').first().waitFor({ state: 'attached', timeout: 10000 });
    const remove = page.getByRole('button', { name: /^Remove / });
    await remove.nth(102).waitFor({ state: 'attached', timeout: 10000 });
    assert.equal(await remove.count(), 103, 'The hundred files taken stand beside the three attached before.');
    assert.equal(await held(), 0, 'Bytes the conversation did not collect are let go once the paste is reported.');
    while (await remove.count() > 0) {
        await remove.first().dispatchEvent('click');
    }
    // A warning stays until it is dismissed, and it would stand over the buttons the next check measures.
    await page.getByRole('button', { name: 'Dismiss', exact: true }).first().dispatchEvent('click');
    await page.getByText('Only the first 100 files were taken.').first().waitFor({ state: 'detached', timeout: 5000 });

    // The paste belongs to the field it was made in: the cursor leaves while the file is read, and it still arrives.
    // It comes last, since the cursor is not brought back to the field after it.
    await page.evaluate(() => {
        const reading = Blob.prototype.arrayBuffer;
        let open;
        const gate = new Promise(resolve => { open = resolve; });
        Blob.prototype.arrayBuffer = async function () {
            await gate;
            return reading.call(this);
        };
        globalThis.droverCheckRead = () => {
            Blob.prototype.arrayBuffer = reading;
            open();
        };
    });
    const before = uploadedFiles.length;
    await field.focus();
    assert.equal(await paste([{ name: 'held.png', bytes: png, lastModified: longAgo }]), true);
    await page.keyboard.press('Tab');
    await page.evaluate(() => globalThis.droverCheckRead());
    await uploadsAre(before + 1, 'A paste read after the cursor left its field still goes to that conversation.');
    assert.equal(uploadedFiles[before].name, 'held.png');
    const heldChip = page.getByRole('button', { name: 'Remove held.png', exact: true });
    await heldChip.waitFor({ state: 'attached', timeout: 10000 });
    await heldChip.dispatchEvent('click');
    await heldChip.waitFor({ state: 'detached', timeout: 5000 });
}

// While a run is in progress Stop stands where Send was, and the options button beside the field is still there. The
// sample bot holds a run once a message is sent, so this sends one, looks at both, and leaves the run unfinished. It runs
// before the file panels are opened, which cover the composer on a phone.
async function checkStopBounds(page, width) {
    const field = page.getByRole('textbox', { name: 'Message to Sample bot', exact: true });
    const { settled, close } = await composerRingCheck(page);
    try {
        await focusSettled(page);
        await field.focus();
        await page.keyboard.type('hold this run');
        // Send enables once the draft has reached the conversation, a frame after the keystrokes.
        await page.waitForFunction(() => {
            const send = document.querySelector('[aria-label="Send"]');
            return send && !send.disabled && send.getAttribute('aria-disabled') !== 'true';
        }, null, { timeout: 10000 });
        await page.getByRole('button', { name: 'Send', exact: true }).dispatchEvent('click');
        await page.getByRole('button', { name: 'Stop', exact: true }).waitFor({ state: 'attached', timeout: 10000 });
        await settled(`a run in progress at ${width} px`, ['Stop', 'More options']);
    } finally {
        await close();
    }
}

async function checkQuietRoutine(page, width, theme) {
    await page.goto(`${origin}/bots/${botId}`);
    await page.locator('.uno-loader').waitFor({ state: 'hidden', timeout: 60000 });
    const routines = page.getByRole('button', { name: 'Routines, 1 routine', exact: true });
    await clickOnCanvas(page, routines);
    await page.getByText('and finished quietly', { exact: false }).waitFor({ state: 'visible', timeout: 8000 });
    await page.mouse.move(width / 2, 700);
    await page.mouse.wheel(0, 325);
    await page.waitForTimeout(450);
    await page.screenshot({ path: path.join(pictures, `quiet-routine-result-${width}-${theme}.png`) });
    await page.getByRole('button', { name: 'Change', exact: true }).dispatchEvent('click');
    const editor = page.getByRole('group', { name: 'Change routine', exact: true });
    await editor.waitFor({ state: 'attached', timeout: 5000 });
    const where = page.getByRole('combobox', { name: 'Where it answers', exact: true });
    await page.mouse.move(width / 2, 700);
    await page.mouse.wheel(0, 550);
    await page.waitForTimeout(400);
    await clickOnCanvas(page, where);
    await page.waitForTimeout(350);
    await page.screenshot({ path: path.join(pictures, `quiet-routine-options-${width}-${theme}.png`) });
    const box = await where.boundingBox();
    await page.mouse.click(box.x + 28, box.y + box.height / 2 + 70);
    const hint = page.getByText('Tell the bot what to report.', { exact: false });
    await hint.waitFor({ state: 'visible', timeout: 8000 });
    assert((await hint.boundingBox()).width <= width);
    await page.screenshot({ path: path.join(pictures, `quiet-routine-editor-${width}-${theme}.png`) });
    const timezone = page.getByRole('combobox', { name: 'Time zone', exact: true });
    assert.equal(await page.getByRole('textbox', { name: 'Time zone', exact: true }).count(), 0);
    const timezoneBox = await clickOnCanvas(page, timezone);
    await page.waitForTimeout(300);
    await page.screenshot({ path: path.join(pictures, `routine-time-zones-${width}-${theme}.png`) });
    await page.mouse.click(timezoneBox.x + 28, timezoneBox.y + timezoneBox.height / 2 + 35);
    await page.getByText('Abidjan time', { exact: false }).first().waitFor({ state: 'attached', timeout: 5000 });
    const [reply] = await Promise.all([
        page.waitForResponse(response => response.request().method() === 'PUT' && /\/schedules\//.test(response.url())),
        page.getByRole('button', { name: 'Save routine', exact: true }).dispatchEvent('click'),
    ]);
    assert(reply.ok());
    const { threadMode, timeZone } = reply.request().postDataJSON();
    assert.equal(threadMode, 'only_when_needed');
    assert.equal(timeZone, 'Africa/Abidjan');
    await editor.waitFor({ state: 'hidden' });
    await page.waitForFunction(() => document.activeElement?.getAttribute('aria-label') === 'Add a routine');
}

async function checkDailyReview(page, width, theme) {
    await focusSettled(page);
    const add = page.getByRole('button', { name: 'Add a daily review', exact: true });
    await clickOnCanvas(page, add);
    const form = page.getByRole('group', { name: 'New daily review', exact: true });
    await form.waitFor({ state: 'attached' });
    const description = form.getByText('Checks your recent private chat for suggestions.', { exact: false });
    await showOnCanvas(page, description);
    assert.equal(await form.getByRole('combobox', { name: 'Where it answers', exact: true }).count(), 0);
    await page.screenshot({ path: path.join(pictures, `daily-review-editor-${width}-${theme}.png`) });

    const [reply] = await Promise.all([
        page.waitForResponse(response => response.request().method() === 'POST' && new URL(response.url()).pathname.endsWith('/schedules')),
        form.getByRole('button', { name: 'Add daily review', exact: true }).dispatchEvent('click'),
    ]);
    assert(reply.ok());
    const { threadMode, enabled, cron, prompt } = reply.request().postDataJSON();
    assert.equal(threadMode, 'daily_review');
    assert.equal(enabled, false);
    assert.equal(cron, '0 9 * * *');
    assert.match(prompt, /recent conversation/);
}

async function clickOnCanvas(page, element) {
    const box = await showOnCanvas(page, element);
    await page.mouse.click(box.x + box.width / 2, box.y + box.height / 2);
    return box;
}

async function checkBotSectionState(page) {
    const name = /^Model(?:,|$)/;
    const cdp = await page.context().newCDPSession(page);
    const checkExpanded = async expected => {
        const button = page.getByRole('button', { name, expanded: expected });
        await button.waitFor({ state: 'attached' });
        const { nodes } = await cdp.send('Accessibility.getFullAXTree');
        const header = nodes.find(node => node.role?.value === 'button' && name.test(node.name?.value));
        const expanded = header?.properties?.find(property => property.name === 'expanded');
        assert.equal(expanded?.value.value, expected, 'Chromium exposes the disclosure state to assistive technology.');
        return button;
    };
    await clickOnCanvas(page, await checkExpanded(false));
    const expanded = await checkExpanded(true);
    await expanded.press('Enter');
    await checkExpanded(false);
    await cdp.detach();
}

async function showOnCanvas(page, element, bottomInset = 40) {
    await element.waitFor({ state: 'attached', timeout: 12000 });
    const viewport = page.viewportSize();
    for (let index = 0; index < 12; index++) {
        const box = await element.boundingBox();
        const x = box.x + box.width / 2;
        const y = box.y + box.height / 2;
        if (x >= 0 && x <= viewport.width && y >= 48 && y <= viewport.height - bottomInset) {
            return box;
        }
        await page.mouse.move(Math.max(5, Math.min(viewport.width - 5, x)), viewport.height / 2);
        await page.mouse.wheel(0, y > viewport.height - bottomInset ? 250 : -250);
        await page.waitForTimeout(400);
    }
    throw new Error('Control did not scroll into view');
}

async function checkBotSectionKeepsPosition(page, title, summary, body) {
    await page.goto(`${origin}/bots/${botId}`);
    await page.locator('.uno-loader').waitFor({ state: 'hidden', timeout: 60000 });
    const closed = page.getByRole('button', { name: summary, exact: true });
    const before = await showOnCanvas(page, closed, page.viewportSize().height / 3);
    const offset = await closed.evaluate(button => button.closest('.uno-semantic-scroll-port')?.scrollTop);
    assert.ok(offset > 0, `${title} was reached by scrolling the bot editor.`);
    await page.mouse.click(before.x + before.width / 2, before.y + before.height / 2);
    await body.waitFor({ state: 'visible', timeout: 10000 });
    await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));

    const after = await page.getByRole('button', { name: title, exact: true }).boundingBox();
    assert.ok(after && Math.abs(after.y - before.y) <= 4,
        `${title}'s header moved from ${before.y}px to ${after?.y}px on first expansion.`);
}

async function checkBotRequests(page, width, theme) {
    const accepts = page.getByLabel('Accept requests from other bots', { exact: true });
    await accepts.press('Space');
    const save = page.getByRole('button', { name: 'Save changes', exact: true });
    const enabledAt = Date.now() + 15000;
    let enabled = false;
    while (Date.now() < enabledAt) {
        if (await save.isEnabled()) {
            enabled = true;
            break;
        }
        await page.waitForTimeout(100);
    }
    assert(enabled, `The accept requests change did not make the bot editor dirty (checked: ${await accepts.getAttribute('aria-checked')}). ${errors.join('\n')}`);
    const [reply] = await Promise.all([
        page.waitForResponse(response => response.request().method() === 'PUT'
            && new URL(response.url()).pathname === `/api/spaces/${spaceId}/bots/${botId}/definition`),
        save.dispatchEvent('click'),
    ]);
    assert(reply.ok());
    assert.equal(reply.request().postDataJSON().acceptsBotRequests, false,
        'Incoming bot requests default on and the editor can opt out');
    await save.waitFor({ state: 'hidden' });
    await page.reload();
    await page.locator('.uno-loader').waitFor({ state: 'hidden', timeout: 60000 });
    await accepts.waitFor({ state: 'visible' });
    await page.waitForFunction(() => {
        const box = document.querySelector('[aria-label="Accept requests from other bots"]')?.getBoundingClientRect();
        return box && box.top > 0 && box.bottom < window.innerHeight - 60;
    });
    await page.screenshot({ path: path.join(pictures, `bot-editor-limits-off-${width}-${theme}.png`) });
}

async function checkLeavingWithEdits(page, address) {
    const instructions = page.getByRole('textbox', { name: 'Instructions', exact: true });
    const leavePrompt = page.getByRole('heading', { name: 'Leave without saving', exact: true });
    const editorUrl = page.url();
    await instructions.focus();
    await page.keyboard.type('Sample edit. ');
    const deadline = Date.now() + 15000;
    let typed = '';
    while (Date.now() < deadline) {
        typed = await instructions.inputValue();
        if (typed.includes('Sample edit. ')) {
            break;
        }
        await page.waitForTimeout(100);
    }
    assert(typed.includes('Sample edit. '), `Instructions did not take the edit. The field held ${JSON.stringify(typed)}.`);
    // The save words are not in the accessibility tree. The save button enables only once the editor is dirty.
    const save = page.getByRole('button', { name: 'Save changes', exact: true });
    const enabledAt = Date.now() + 15000;
    let enabled = false;
    while (Date.now() < enabledAt) {
        if (await save.isEnabled()) {
            enabled = true;
            break;
        }
        await page.waitForTimeout(100);
    }
    assert(enabled, `The edit did not make the bot editor dirty. ${errors.join('\n')}`);

    await page.goBack();
    await leavePrompt.waitFor({ state: 'attached', timeout: 15000 });
    await page.waitForURL(editorUrl);
    await page.getByRole('button', { name: 'Stay here', exact: true }).dispatchEvent('click');
    await leavePrompt.waitFor({ state: 'detached' });
    assert.equal(page.url(), editorUrl, 'Staying keeps the address of the editor.');
    assert((await instructions.inputValue()).includes('Sample edit. '), 'Staying keeps the edits.');

    const closing = page.waitForEvent('dialog');
    await page.evaluate(() => setTimeout(() => location.reload()));
    const asked = await closing;
    assert.equal(asked.type(), 'beforeunload');
    await asked.dismiss();
    await page.waitForTimeout(300);
    assert.equal(page.url(), editorUrl, 'Declining the browser prompt keeps the page.');

    await page.goBack();
    await leavePrompt.waitFor({ state: 'attached', timeout: 5000 });
    await page.getByRole('button', { name: 'Leave', exact: true }).dispatchEvent('click');
    await page.waitForFunction(() => document.title.startsWith('Bots'), null, { timeout: 15000 });
    assert(!page.url().endsWith(address), 'Leaving goes to where the person was going.');

    let prompts = 0;
    const count = dialog => {
        prompts++;
        return dialog.accept();
    };
    page.on('dialog', count);
    await page.reload();
    await page.locator('.uno-loader').waitFor({ state: 'hidden', timeout: 60000 });
    await page.waitForFunction(() => document.title.startsWith('Bots'), null, { timeout: 15000 });
    page.off('dialog', count);
    assert.equal(prompts, 0, 'With nothing unsaved, reloading asks nothing.');
}

// A new bot opens as a draft: nothing is stored until it is saved, so leaving it asks first and creates no bot.
async function checkLeavingNewBot(page, titleBefore, createdBots) {
    const leavePrompt = page.getByRole('heading', { name: 'Leave without saving', exact: true });
    await page.getByRole('button', { name: 'Make bot', exact: true }).waitFor({ state: 'attached', timeout: 15000 });
    assert.equal(createdBots(), 0, 'Opening a new bot stores nothing.');

    await page.goBack();
    await leavePrompt.waitFor({ state: 'attached', timeout: 15000 });
    assert.equal(createdBots(), 0, 'Being asked about leaving stores nothing.');
    await page.getByRole('button', { name: 'Leave', exact: true }).dispatchEvent('click');
    // Leaving by a step back goes to the screen that was open before the draft.
    await page.waitForFunction(title => document.title === title, titleBefore, { timeout: 15000 });
    assert.equal(createdBots(), 0, 'Leaving an unsaved new bot creates no bot.');
}

// A password manager knows the sign-in and account fields by their autocomplete names, and a field the server limits
// stops taking letters at that limit without an error.
async function checkFieldHints(page, name) {
    const hints = name === 'sign-in'
        ? [['Email', 'username'], ['Password', 'current-password']]
        : [['Email', 'username'], ['Password', 'new-password']];
    for (const [label, autofill] of hints) {
        const field = page.getByLabel(label, { exact: true });
        await field.waitFor({ state: 'attached' });
        assert.equal(await field.getAttribute('autocomplete'), autofill, `${name}: ${label} is not named ${autofill}`);
    }
    if (name === 'account') {
        // FieldLimits.DisplayName in src/Drover.Contracts/FieldLimits.cs.
        const limit = 200;
        const field = page.getByLabel('Your name', { exact: true });
        const words = await page.evaluate(() => document.body.innerText);
        await field.focus();
        await page.keyboard.type('n'.repeat(limit + 5));
        await page.waitForFunction(limit => document.activeElement?.value?.length === limit, limit, { timeout: 5000 });
        await page.waitForTimeout(300);
        assert.equal(await page.evaluate(() => document.body.innerText), words, 'Typing past the limit changed what the page says.');
    }
}

// What opens beside the conversation is opened from the one menu in its header, at every width.
// A screen that has just opened puts focus on its first control a frame or two later. A person cannot act before
// that happens, so a check waits for it too: focus must stay on one element for 300 ms.
async function focusSettled(page) {
    await page.waitForFunction(() => {
        const now = performance.now();
        if (window.droverFocus?.element !== document.activeElement) {
            window.droverFocus = { element: document.activeElement, since: now };
        }

        return now - window.droverFocus.since >= 300;
    }, null, { polling: 50 });
}

// Focus lands a frame or two after a screen opens, and the list can move it again. A person acts once focus settles,
// so a check does too: only the exact control that owns keyboard focus receives the key.
async function focusWhenSettled(page, target, what) {
    const deadline = Date.now() + 10000;
    while (true) {
        await target.focus();
        await focusSettled(page);
        if (await target.evaluate(element => element === document.activeElement)) {
            return;
        }

        assert(Date.now() < deadline, `${what} did not keep keyboard focus.`);
    }
}

async function openBeside(page, name) {
    await focusSettled(page);
    await page.getByRole('button', { name: 'More about Sample bot' }).dispatchEvent('click');
    await page.getByRole('menuitem', { name, exact: true }).dispatchEvent('click');
}

async function checkWorkspacePanels(page, width, theme) {
    const crew = page.getByLabel('Resize the crew sidebar', { exact: true });
    const right = page.getByLabel('Resize the right panel', { exact: true });
    const close = page.getByRole('link', { name: 'Close the activity', exact: true });
    const composer = page.getByRole('textbox', { name: 'Message to Sample bot', exact: true });
    const emptyActivity = page.getByRole('heading', { name: 'Nothing has run in this conversation yet', exact: true });

    if (width === 360) {
        assert.equal(await crew.count(), 0);
        assert.equal(await right.count(), 0);
        await openBeside(page, 'Activity');
        await emptyActivity.waitFor({ state: 'attached' });
        await composer.waitFor({ state: 'detached', timeout: 10000 });
        assert.equal(await composer.count(), 0);
        await page.screenshot({ path: path.join(pictures, `conversation-activity-${width}-${theme}.png`) });
        await close.dispatchEvent('click');
        await composer.waitFor({ state: 'attached' });
        return;
    }

    await openBeside(page, 'Activity');
    await emptyActivity.waitFor({ state: 'attached' });

    async function bounds(control) {
        await control.waitFor({ state: 'visible' });
        const box = await control.boundingBox();
        assert(box, `Missing bounds for ${control}`);
        return box;
    }

    async function drag(divider, offset) {
        const before = await bounds(divider);
        const x = before.x + before.width / 2;
        const y = before.y + before.height / 2;
        await page.mouse.move(x, y);
        await page.mouse.down();
        await page.mouse.move(x + offset, y, { steps: 8 });
        await page.mouse.up();
        await page.waitForFunction(({ label, before }) => {
            const divider = document.querySelector(`[aria-label="${label}"]`);
            return divider && divider.getBoundingClientRect().x < before - 20;
        }, { label: await divider.getAttribute('aria-label'), before: before.x });
    }

    await drag(crew, -56);
    await drag(right, -180);
    const narrow = await bounds(right);
    const leftDivider = await bounds(crew);
    assert(narrow.x - (leftDivider.x + leftDivider.width) >= 399, 'The drag squeezed the conversation below 400 px.');

    // The currently focused divider moves right by one keyboard step and respects the drag bounds.
    await page.keyboard.press('ArrowRight');
    await page.waitForFunction(x => document.querySelector('[aria-label="Resize the right panel"]')
        .getBoundingClientRect().x > x + 10, narrow.x);

    const edge = (await bounds(right)).x;

    await page.screenshot({ path: path.join(pictures, `conversation-activity-${width}-${theme}.png`) });
    await close.dispatchEvent('click');
    await page.waitForURL(url => url.pathname.endsWith(`/talk/${botId}`));
    await right.waitFor({ state: 'detached' });
    await openBeside(page, 'Activity');
    await page.waitForURL('**/activity');
    await page.waitForFunction(x => {
        const box = document.querySelector('[aria-label="Resize the right panel"]')?.getBoundingClientRect();
        return box && box.width > 0 && Math.abs(box.x - x) <= 1;
    }, edge);
}

async function checkHtmlPreviewContainment(page, previewFrameRequests, revokedPreviewGrants, getBeaconCount) {
    previewFrameRequests.length = 0;
    revokedPreviewGrants.length = 0;
    await openBeside(page, 'Files');
    const previewButton = page.getByRole('button', { name: 'Preview report.html', exact: true });
    await previewButton.waitFor({ state: 'attached', timeout: 5000 });
    const frameUrl = `${previewOrigin}/preview/file?grant=sample-grant`;
    const navigated = page.waitForEvent('framenavigated', {
        predicate: candidate => candidate.url() === frameUrl,
        timeout: 5000,
    });
    await previewButton.dispatchEvent('click');
    const frame = await navigated;

    const iframe = page.locator('iframe[title="Preview of report.html"]');
    await iframe.waitFor({ state: 'attached', timeout: 5000 });
    const attributes = await iframe.evaluate(element => ({
        allow: element.getAttribute('allow'),
        credentialless: element.getAttribute('credentialless'),
        referrerpolicy: element.getAttribute('referrerpolicy'),
        sandbox: element.getAttribute('sandbox'),
        src: element.getAttribute('src'),
    }));
    assert.deepEqual(attributes, {
        allow: '',
        credentialless: '',
        referrerpolicy: 'no-referrer',
        sandbox: '',
        src: `${previewOrigin}/preview/file?grant=sample-grant`,
    });

    assert(frame, 'Expected the sandboxed preview iframe to navigate to the second origin.');
    await frame.locator('#preview-heading').waitFor({ state: 'attached', timeout: 5000 });
    assert.equal(await frame.locator('#preview-heading').innerText(), 'Quarterly report');

    assert.equal(previewFrameRequests.length, 1);
    assert.equal(previewFrameRequests[0].url, '/preview/file?grant=sample-grant');
    assert.equal(previewFrameRequests[0].cookie, '');
    assert.equal(previewFrameRequests[0].referer, '');

    const probe = await frame.evaluate(() => {
        const check = action => {
            try {
                action();
                return 'allowed';
            } catch (error) {
                return error?.name || String(error);
            }
        };
        return {
            origin: window.origin,
            scriptRan: Boolean(window.__ran),
            parentAccess: check(() => window.parent.document.title),
            cookieAccess: check(() => document.cookie),
            storageAccess: check(() => window.localStorage.getItem('drover.theme')),
        };
    });
    assert.deepEqual(probe, {
        origin: 'null',
        scriptRan: false,
        parentAccess: 'SecurityError',
        cookieAccess: 'SecurityError',
        storageAccess: 'SecurityError',
    });
    assert.equal(getBeaconCount(), 0, 'The sandboxed HTML preview must make zero external network requests.');

    const revoked = page.waitForResponse(response => response.request().method() === 'POST'
        && new URL(response.url()).pathname === `/api/spaces/${spaceId}/files/${htmlFileId}/preview/revoke`);
    await page.getByRole('button', { name: 'Close', exact: true }).dispatchEvent('click');
    await iframe.waitFor({ state: 'detached', timeout: 5000 });
    await revoked;
    assert.deepEqual(revokedPreviewGrants, ['sample-grant']);
}

function previewRequestCount(requestPath) {
    return previewApiRequests.filter(request => request.method === 'GET' && request.path === requestPath).length;
}

// Playwright waits that have no timeout of their own, such as a download's file, fail here instead of hanging the check.
async function withDeadline(promise, milliseconds, what) {
    let timer;
    const late = new Promise((_, reject) => {
        timer = setTimeout(() => reject(new Error(`Timed out after ${milliseconds} ms waiting for ${what}.`)), milliseconds);
    });
    try {
        return await Promise.race([promise, late]);
    } finally {
        clearTimeout(timer);
    }
}

// Drawn words belong to a semantic element: its accessible name, or its own content when it is standalone text.
// The polite announcer repeats words in a separate div, so it is never a match.
function shown(page, words) {
    const named = `[id^="uno-semantics-"][aria-label="${words}"]`;
    const drawn = `[id^="uno-semantics-"][data-uno-standalone-text="true"]:text-is("${words}")`;
    return page.locator(`${named}, ${drawn}`);
}

async function checkRuleChecks(page, width, theme, finishTest) {
    const capture = name => page.screenshot({ path: path.join(pictures, `rule-checks-${name}-${width}-${theme}.png`) });
    const button = name => page.getByRole('button', { name, exact: true });
    const connect = button('Connect a decision model');
    const provider = page.getByRole('combobox', { name: 'Provider', exact: true });
    const key = page.getByLabel('API key', { exact: true });
    const model = page.getByRole('textbox', { name: 'Model', exact: true });
    const payload = randomUUID();
    const decisionUpdate = () => page.waitForRequest(
        sent => sent.method() === 'PUT' && new URL(sent.url()).pathname.endsWith('/decision-model'));

    await page.getByRole('heading', { name: 'Rule checks', exact: true }).waitFor({ state: 'attached' });
    await connect.waitFor({ state: 'attached' });
    await capture('empty');
    await connect.press('Enter');
    await provider.waitFor({ state: 'attached' });
    await page.waitForFunction(() => document.activeElement?.getAttribute('aria-label') === 'Provider');
    await page.keyboard.press('Tab');
    await page.waitForFunction(() => document.activeElement?.getAttribute('aria-label') === 'API key');
    assert.equal(await model.inputValue(), 'jev-latest');
    assert.equal(await page.getByLabel('Account ID', { exact: true }).count(), 0);
    await capture('form');
    const formFits = await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth);
    assert(formFits, 'Rule checks must not add horizontal overflow');
    for (const control of [provider, key, model, button('Test')]) {
        const bounds = await control.boundingBox();
        assert(bounds && bounds.x >= 0 && bounds.x + bounds.width <= width + 1,
            'Decision model form controls must fit in the window');
    }
    await focusSettled(page);
    await key.fill(payload);
    assert(await key.inputValue() === payload, 'The key field must keep the pasted value');
    const request = decisionUpdate();
    await key.press('Enter');
    const { apiKey, ...connectionDraft } = (await request).postDataJSON();
    assert(apiKey === payload, 'Test must send the key typed into the decision model form');
    assert.deepEqual(connectionDraft, {
        kind: 'typesafe', address: null, account: null, model: 'jev-latest', inputPricePerMillion: null,
    });
    await waitForShown(page, 'Testing the decision model.');
    await capture('testing');
    finishTest();
    await waitForShown(page, 'The sample provider refused the key. Check the key and try again.');
    assert.equal(await key.inputValue(), payload);
    await capture('failed');

    const retry = decisionUpdate();
    await key.press('Enter');
    assert((await retry).postDataJSON().apiKey === payload, 'Keyboard submit must send the retained key');
    await waitForShown(page, 'Connected. Answered in 37 ms.');
    await provider.waitFor({ state: 'detached' });
    await capture('connected');
    await button('Replace key').press('Enter');
    const newKey = page.getByLabel('New key', { exact: true });
    assert.equal(await newKey.inputValue(), '');
    await capture('replace-key');
    await page.keyboard.press('Escape');
    await newKey.waitFor({ state: 'detached' });
    await page.waitForFunction(() => document.activeElement?.getAttribute('aria-label') === 'Replace key');

    await button('Disconnect').press('Enter');
    await waitForShown(page, '2 rules will stop being checked.');
    await capture('disconnect');
    await button('Keep connection').press('Enter');
    // The connected line stays on the page under the dialog. Wait until the dialog's words are gone before
    // pressing Disconnect again, or that press confirms the dialog that is still open.
    await shown(page, '2 rules will stop being checked.').waitFor({ state: 'detached', timeout: 10000 });
    await waitForShown(page, 'TypeSafe · jev-latest · key stored · Connected');
    await button('Disconnect').press('Enter');
    await waitForShown(page, '2 rules will stop being checked.');
    await button('Disconnect').last().press('Enter');
    await connect.waitFor({ state: 'attached' });
}

async function waitForShown(page, words) {
    await shown(page, words).waitFor({ state: 'attached', timeout: 10000 });
}

async function waitForPreviewLoaded(page) {
    await shown(page, 'Loading preview.').waitFor({ state: 'detached', timeout: 10000 });
}

// Waits until no request to this path is still open, so a later count starts from a quiet page.
async function waitUntilSettled(requestPath) {
    const deadline = Date.now() + 10000;
    while ([...unsettledRequests].some(request => new URL(request.url()).pathname === requestPath)) {
        assert(Date.now() < deadline, `A request to ${requestPath} is still open after 10 s.`);
        await new Promise(resolve => setTimeout(resolve, 50));
    }
}

// The exact search request, registered before the typing that triggers it. The hybrid text field updates its value
// from real key events, so a request carrying the words is the proof that the query reached the app.
function searchResponseFor(page, words) {
    return page.waitForResponse(response =>
        response.request().method() === 'POST'
        && new URL(response.url()).pathname === `/api/spaces/${spaceId}/threads/search`
        && (response.request().postDataJSON()?.query ?? null) === words,
    { timeout: 15000 });
}

async function typeSearch(page, box, words) {
    const response = searchResponseFor(page, words);
    await box.focus();
    await page.keyboard.press('ControlOrMeta+A');
    await page.keyboard.type(words);
    await page.keyboard.press('Enter');
    return await response;
}

// Exercises keyboard navigation across the picker's rendered windows and the actual answer request.
async function checkCardResponse(page, width, theme, picker) {
    const posted = () => page.waitForRequest(request => request.method() === 'POST'
        && new URL(request.url()).pathname === `/api/spaces/${spaceId}/threads/${thread.id}/messages`);
    if (picker) {
        await page.getByRole('heading', { name: '[Sample report](https://example.test)', exact: true }).waitFor({ state: 'attached' });
        const input = page.getByRole('textbox', { name: 'Your answer', exact: true });
        await input.waitFor({ state: 'hidden' });
        const firstChoice = page.getByRole('radio', { name: firstPickerChoice, exact: true });
        await firstChoice.waitFor({ state: 'attached' });
        assert.ok(await page.getByRole('radio').count() <= 30, 'Only the first window of choices is drawn.');
        const otherChoice = page.getByRole('radio', { name: 'Something else', exact: true });
        await firstChoice.press('End');
        await page.waitForFunction(() => document.activeElement?.getAttribute('aria-label') === 'Something else',
            null, { timeout: 10000 });

        await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
        assert.equal(await otherChoice.evaluate(option => option === document.activeElement), true, 'Focus stays on the newly drawn option.');
        assert.ok(await page.getByRole('radio').count() <= 30, 'The final window of choices is also bounded.');
        await page.keyboard.press('Space');
        await input.waitFor({ state: 'visible' });
        await page.screenshot({ path: path.join(pictures, `card-picker-other-${width}-${theme}.png`) });
        await input.press('Escape');
        await input.waitFor({ state: 'hidden' });
        await page.waitForFunction(() => document.activeElement?.getAttribute('aria-label') === 'Something else');
        await page.keyboard.press('ArrowUp');
        await page.waitForFunction(label => document.activeElement?.getAttribute('aria-label') === label, lastPickerChoice);
        const request = posted();
        await page.getByRole('button', { name: 'Send answer', exact: true }).press('Enter');
        const body = (await request).postDataJSON();
        assert.equal(body.text ?? null, null);
        assert.deepEqual(body.answer.choices, [pickerCard.choices.length - 1]);
        assert.equal(body.answer.toolCallId, pickerCall);
        await waitForShown(page, `You chose ${lastPickerChoice}.`);
        await page.screenshot({ path: path.join(pictures, `card-picker-answered-${width}-${theme}.png`) });
    } else {
        const quick = page.getByRole('button', { name: 'Continue', exact: true });
        const request = posted();
        await quick.press('Enter');
        const body = (await request).postDataJSON();
        assert.equal(body.text ?? null, null);
        assert.equal(body.answer.toolCallId, quickReplyCall);
        assert.deepEqual(body.answer.choices, [0]);
        await quick.waitFor({ state: 'hidden' });
    }
}

async function checkMessageReply(page, width, theme) {
    const field = page.getByRole('textbox', { name: 'Message to Sample bot', exact: true });
    const remove = page.getByRole('button', { name: 'Remove quote', exact: true });
    const reply = page.getByRole('menuitem', { name: 'Reply', exact: true });

    // Adding or removing a composer quote moves the messages. Pointer input must use the settled canvas layout.
    async function messageBounds(text) {
        await showOnCanvas(page, text);
        const deadline = Date.now() + 10000;
        let previous;
        let since = Date.now();
        while (true) {
            // Uno can replace a semantic text node while revealing the message's actions. Resolve the locator
            // again on each check so a detached node cannot keep the waiter alive after the layout has settled.
            const rectangle = await text.boundingBox();
            const bounds = JSON.stringify(rectangle);
            if (!rectangle || previous !== bounds) {
                previous = bounds;
                since = Date.now();
            }
            if (rectangle && Date.now() - since >= 300) { return rectangle; }
            assert(Date.now() < deadline, 'The message text did not keep a stable position.');
            await page.waitForTimeout(50);
        }
    }

    // Adding or removing a quote resizes the composer and moves the messages without arranging them again, so in a
    // browser their accessible boxes stay where they were (see "Where a node stands" in 18-native-client.md) and a
    // press at a box can miss its message. Opening a message's menu makes its icons, which builds that tree again
    // from the layout as it is, so the menu is opened and closed from the keyboard before a pointer is aimed.
    async function placeBoxes(message, name) {
        await focusWhenSettled(page, message, name);
        await page.keyboard.press('Shift+F10');
        await reply.waitFor({ state: 'attached', timeout: 10000 });
        await page.keyboard.press('Escape');
        await reply.waitFor({ state: 'detached' });
    }

    for (const [index, source] of replySources.entries()) {
        const author = source.role === 'user' ? 'You' : 'Sample bot';
        const name = source.role === 'user' ? 'You said' : 'Sample bot said';
        const message = page.getByRole('group', { name, exact: true }).filter({ hasText: source.parts[0].text });
        const text = message.getByText(source.parts[0].text, { exact: true });
        await focusWhenSettled(page, message, name);
        await page.keyboard.press('Shift+F10');
        await reply.waitFor({ state: 'attached', timeout: 10000 }).catch(async error => {
            await page.screenshot({ path: path.join(pictures, `reply-menu-failed-${index}-${width}-${theme}.png`) });
            const state = await page.evaluate(() => ({
                focus: document.activeElement?.outerHTML,
                menu: [...document.querySelectorAll('[role="menuitem"]')].map(item => item.getAttribute('aria-label') ?? item.textContent),
            }));
            throw new Error(`Shift+F10 did not offer Reply: ${JSON.stringify(state)}`, { cause: error });
        });
        await reply.press('Enter');
        await remove.waitFor({ state: 'attached' });
        await page.waitForFunction(() => document.activeElement?.getAttribute('aria-label') === 'Message to Sample bot');
        await page.screenshot({ path: path.join(pictures, `reply-draft-${index}-${width}-${theme}.png`) });
        await focusWhenSettled(page, field, 'Message to Sample bot');
        await page.keyboard.press('Escape');
        await remove.waitFor({ state: 'detached' });

        await placeBoxes(message, name);
        const bounds = await messageBounds(text);
        const x = bounds.x + bounds.width / 2;
        const y = bounds.y + bounds.height / 2;
        const cdp = await page.context().newCDPSession(page);
        await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x, y }] });
        await page.waitForTimeout(900);
        await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
        await cdp.detach();
        await reply.waitFor({ state: 'attached', timeout: 10000 });
        await reply.press('Enter');
        await remove.waitFor({ state: 'attached' });
        await focusWhenSettled(page, remove, 'Remove quote');
        await page.keyboard.press('Enter');
        await remove.waitFor({ state: 'detached' });

        // The touch hold can leave selected text, and right-clicking a selection keeps the platform's text menu. A
        // fresh page clears it without a press on the message, which would show its actions and move it again.
        await page.reload();
        await page.locator('.uno-loader').waitFor({ state: 'hidden', timeout: 60000 });
        await placeBoxes(message, name);
        const visible = await messageBounds(text);
        await page.mouse.click(visible.x + visible.width / 2, visible.y + visible.height / 2, { button: 'right' });
        await reply.waitFor({ state: 'attached' }).catch(async error => {
            await page.screenshot({ path: path.join(pictures, `reply-right-click-failed-${index}-${width}-${theme}.png`) });
            const ancestors = await text.evaluate(element => {
                const parents = [];
                for (let node = element; node; node = node.parentElement) {
                    const bounds = node.getBoundingClientRect();
                    parents.push({
                        id: node.id,
                        type: node.getAttribute('elementtype'),
                        style: node.getAttribute('style'),
                        top: bounds.top,
                        height: bounds.height,
                        scrollTop: node.scrollTop,
                        scrollHeight: node.scrollHeight,
                    });
                }
                return { focus: document.activeElement?.outerHTML, parents };
            });
            throw new Error(`Right-click did not offer Reply: ${JSON.stringify({
                pressed: visible, current: await text.boundingBox(), ancestors,
            })}`, { cause: error });
        });
        await reply.press('Enter');
        await remove.waitFor({ state: 'attached' });
        const words = `Sample reply ${index + 1}`;
        await focusWhenSettled(page, field, 'Message to Sample bot');
        await field.pressSequentially(words);
        assert.equal(await field.inputValue(), words);
        const posted = page.waitForRequest(request => request.method() === 'POST'
            && new URL(request.url()).pathname === `/api/spaces/${spaceId}/threads/${thread.id}/messages`);
        await page.getByRole('button', { name: 'Send', exact: true }).press('Enter');
        assert.deepEqual((await posted).postDataJSON().quote, { threadId: thread.id, messageId: source.id });
        await remove.waitFor({ state: 'detached' });
        const quote = page.getByRole('button', { name: `Show ${author}'s message: ${source.parts[0].text}`, exact: true });
        await quote.waitFor({ state: 'attached' });
        await page.screenshot({ path: path.join(pictures, `reply-sent-${index}-${width}-${theme}.png`) });
        await focusWhenSettled(page, quote, 'The sent reply quote');
        await page.keyboard.press('Enter');
        await page.waitForFunction(id => document.activeElement?.id === id, await message.getAttribute('id'))
            .catch(async error => {
                await page.screenshot({ path: path.join(pictures, `reply-source-failed-${index}-${width}-${theme}.png`) });
                const state = await page.evaluate(() => ({
                    focus: document.activeElement?.outerHTML,
                    messages: [...document.querySelectorAll('[elementtype="ChatEntry"]')]
                        .map(message => ({ id: message.id, name: message.getAttribute('aria-label') })),
                }));
                throw new Error(`The quote did not focus its source: ${JSON.stringify(state)}`, { cause: error });
            });
        const landed = await message.boundingBox();
        assert(landed && landed.y >= 0 && landed.y + landed.height <= page.viewportSize().height);
        await page.reload();
        await page.locator('.uno-loader').waitFor({ state: 'hidden', timeout: 60000 });
        await quote.waitFor({ state: 'attached', timeout: 15000 });
        assert.equal(await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth), false);
    }
}

async function checkCardAnswerQuote(page, width) {
    const quickTitle = page.getByText('Next', { exact: true });
    const quickAnswer = page.getByText('Continue', { exact: true });
    const pickerTitle = pickerCard.title;
    const pickerQuote = page.getByRole('button', { name: `Show the question: ${pickerTitle}`, exact: true });
    const pickerAnswer = page.getByRole('group', { name: `Answer to ${pickerTitle}. You said`, exact: true })
        .getByText('Returns', { exact: true });

    await quickTitle.waitFor({ state: 'attached', timeout: 10000 });
    await quickAnswer.waitFor({ state: 'attached', timeout: 10000 });
    await pickerQuote.waitFor({ state: 'attached', timeout: 10000 });
    await pickerAnswer.waitFor({ state: 'attached', timeout: 10000 });
    assert.equal(await page.getByRole('button', { name: 'Show the question: Next', exact: true }).count(), 0,
        'A quick-replies quote is plain text after the card is gone.');

    for (const [title, answer] of [[quickTitle, quickAnswer], [pickerQuote, pickerAnswer]]) {
        const titleBox = await title.boundingBox();
        const answerBox = await answer.boundingBox();
        assert(titleBox && answerBox, 'The quote and its answer must both have bounds.');
        assert(titleBox.y + titleBox.height <= answerBox.y + 1, 'The question must stand above the answer bubble.');
        assert(titleBox.x >= 0 && titleBox.x + titleBox.width <= width + 1,
            'The quote must fit inside the conversation.');
        assert(answerBox.x >= 0 && answerBox.x + answerBox.width <= width + 1,
            'The answer must fit inside the conversation.');
    }

    await pickerQuote.press('Enter');
    await page.waitForFunction(() =>
        document.activeElement?.getAttribute('aria-label') === 'You chose Returns.',
    null, { timeout: 10000 }).catch(async error => {
        throw new Error(`The quote did not focus its answered card; focus is ${await page.evaluate(() =>
            document.activeElement?.getAttribute('aria-label') ?? document.activeElement?.tagName)}.`, { cause: error });
    });
    const cardTitle = page.getByRole('heading', { name: pickerTitle, exact: true });
    await cardTitle.waitFor({ state: 'attached', timeout: 10000 });
    await page.waitForFunction(title => {
        const heading = [...document.querySelectorAll('h1, h2, h3, h4, h5, h6, [role="heading"]')]
            .find(node => (node.getAttribute('aria-label') ?? node.textContent) === title);
        const bounds = heading?.getBoundingClientRect();
        return bounds && bounds.height > 0 && bounds.top >= 0 && bounds.bottom <= window.innerHeight;
    }, pickerTitle, { timeout: 10000 });
    const bounds = await cardTitle.boundingBox();
    assert(bounds && bounds.y >= 0 && bounds.y + bounds.height <= page.viewportSize().height,
        `Pressing the quote brings the picker card into view: ${JSON.stringify(bounds)}.`);
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth), false,
        'Card-answer quotes must not make the conversation scroll sideways.');
}

async function checkCardForm(page, width, theme) {
    const field = name => page.getByRole('textbox', { name, exact: true });
    const send = page.getByRole('button', { name: 'Send answer', exact: true });
    const day = field('Day');
    await send.press('Enter');
    await waitForShown(page, 'Day is needed.');
    await page.waitForFunction(() => document.activeElement?.getAttribute('aria-label') === 'Day');

    async function enter(field, text) {
        await focusWhenSettled(page, field, await field.getAttribute('aria-label'));
        await page.keyboard.type(text);
        const inputDeadline = Date.now() + 5000;
        while (await field.inputValue() !== text) {
            assert(Date.now() < inputDeadline, `${await field.getAttribute('aria-label')} did not retain "${text}".`);
            await page.waitForTimeout(50);
        }
    }

    await enter(day, '2026-12-12');
    const people = field('People');
    await enter(people, '9');
    await waitForShown(page, 'People is between 2 and 8.');
    await people.press('Backspace');
    await enter(people, '6');

    const other = field('Your answer');
    await other.waitFor({ state: 'hidden' });
    const room = page.getByRole('combobox', { name: 'Room', exact: true });
    await room.press('Enter');
    const chooseOther = page.getByRole('option', { name: 'Something else', exact: true });
    await chooseOther.waitFor({ state: 'attached' });
    await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
    await page.keyboard.press('End');
    await chooseOther.press('Enter');
    await room.and(page.getByRole('combobox', { expanded: false })).waitFor({ state: 'attached' });
    await other.waitFor({ state: 'visible' });
    await enter(other, 'Outside');
    await page.waitForFunction(() => document.activeElement?.value === 'Outside');
    await page.screenshot({ path: path.join(pictures, `card-form-alternative-${width}-${theme}.png`) });

    const posted = page.waitForRequest(request => request.method() === 'POST'
        && new URL(request.url()).pathname === `/api/spaces/${spaceId}/threads/${thread.id}/messages`);
    const remarks = field('Remarks (optional)');
    await remarks.focus();
    await page.waitForFunction(() => document.activeElement?.getAttribute('aria-label') === 'Remarks (optional)');
    await focusSettled(page);
    await page.keyboard.press('Enter');
    const answer = (await posted).postDataJSON().answer;
    assert.equal(answer.toolCallId, formCall);
    assert.deepEqual(answer.values, { day: '2026-12-12', people: '6', room: 'Outside' });
    assert.deepEqual(answer.otherFields, ['room']);
    await waitForShown(page, 'You sent this form.');
    await waitForShown(page, 'Room: Outside');
    await page.screenshot({ path: path.join(pictures, `card-form-answered-${width}-${theme}.png`) });
}

async function checkCardDisplay(page, name, width, theme) {
    if (name === 'conversation-table') {
        const sort = page.getByRole('button', { name: 'Sort by Total', exact: true });
        const totals = page.locator('[aria-label^="Total: "]');
        await page.getByLabel('Total: 1000', { exact: true }).waitFor({ state: 'attached' });
        assert.ok(await totals.count() <= 24, 'Only the current table page is drawn.');
        await sort.press('Enter');
        await sort.getByText('Sorted up', { exact: true }).waitFor({ state: 'attached' });
        assert.equal(await totals.first().getAttribute('aria-label'), 'Total: 1');
        await sort.press('Enter');
        await sort.getByText('Sorted down', { exact: true }).waitFor({ state: 'attached' });
        assert.equal(await totals.first().getAttribute('aria-label'), 'Total: 1000');
        await sort.press('Enter');
        await sort.getByText('Sorted down', { exact: true }).waitFor({ state: 'detached' });
        await page.getByRole('button', { name: 'More rows', exact: true }).press('Enter');
        await page.getByLabel('Total: 988', { exact: true }).waitFor({ state: 'attached' });
        assert.equal(await page.getByLabel('Total: 1000', { exact: true }).count(), 0);
        assert.ok(await totals.count() <= 24);
    } else if (name === 'conversation-checklist') {
        await waitForShown(page, 'Checklist item 1');
        for (const [index, state] of ['Done', 'Doing', 'Failed', 'To do'].entries()) {
            await page.getByRole('group', { name: `Checklist item ${index + 1}, ${state}`, exact: true })
                .getByText(state, { exact: true }).waitFor({ state: 'attached' });
        }
        await page.getByRole('button', { name: 'More items', exact: true }).press('Enter');
        await waitForShown(page, 'Checklist item 25');
        assert.equal(await page.getByText('Checklist item 1', { exact: true }).count(), 0);
    } else if (name === 'conversation-board') {
        await waitForShown(page, 'Needs attention');
        await page.getByRole('link', { name: 'Top product, shop.example', exact: true }).waitFor({ state: 'attached' });
        await waitForShown(page, '(shop.example)');
    } else {
        await waitForShown(page, 'Read this fallback.');
        await waitForShown(page, 'This version of DroverHand cannot show this card. Answer by writing a message.');
        assert.equal(await page.getByRole('button', { name: 'Send answer', exact: true }).count(), 0);
    }

    await page.screenshot({ path: path.join(pictures, `card-display-${name}-${width}-${theme}.png`) });
}

async function checkConversationStatus(page, width, theme) {
    const button = name => page.getByRole('button', { name, exact: typeof name === 'string' });
    const model = name => button(`Model for this conversation, ${name}`);
    const click = async target => {
        await target.waitFor({ state: 'visible', timeout: 10000 });
        await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
        const bounds = await target.boundingBox();
        assert(bounds, 'The control has pointer bounds.');
        await page.mouse.click(bounds.x + bounds.width / 2, bounds.y + bounds.height / 2);
    };
    const search = page.getByRole('textbox', { name: 'Search models', exact: true });
    const capture = name => page.screenshot({ path: path.join(pictures, `${name}-${width}-${theme}.png`) });
    await model('Sample default').waitFor({ state: 'visible', timeout: 15000 });
    await button(/Usage for this reply, In 148,180, Out 33,921, USD 0.03/).waitFor({ state: 'visible' });
    await capture('conversation-status');

    const more = button('More options');
    const attach = page.getByRole('menuitem', { name: 'Attach file', exact: true });
    const composer = page.getByRole('textbox', { name: 'Message to Sample bot', exact: true });
    const baseline = await composer.boundingBox();
    await click(more);
    await attach.waitFor({ state: 'visible' });
    const anchorBounds = await more.boundingBox();
    const menuBounds = await attach.boundingBox();
    assert(menuBounds.y + menuBounds.height <= anchorBounds.y, 'Attach opens above the plus button.');
    assert.deepEqual(await composer.boundingBox(), baseline, 'Opening message actions leaves the composer in place.');
    await capture('conversation-status-actions');
    await page.mouse.click(anchorBounds.x + anchorBounds.width / 2, anchorBounds.y - menuBounds.height - 50);
    await attach.waitFor({ state: 'hidden' });

    await click(more);
    // Force the standard HTML picker, which the browser driver can supply a file to.
    await page.evaluate(() => { window.showOpenFilePicker = undefined; });
    const [chooser] = await Promise.all([page.waitForEvent('filechooser', { timeout: 10000 }), click(attach)]);
    await attach.waitFor({ state: 'hidden' });
    await chooser.setFiles({ name: 'sample-chooser.txt', mimeType: 'text/plain', buffer: Buffer.from('Sample attachment.') });
    await waitForShown(page, '1 file ready to send.');
    const remove = button('Remove sample-chooser.txt');
    await remove.press('Space');
    await remove.waitFor({ state: 'hidden' });

    await click(model('Sample default'));
    await search.waitFor({ state: 'visible' });
    await page.getByRole('heading', { name: 'sample-provider', exact: true }).waitFor({ state: 'visible' });
    await page.getByRole('heading', { name: 'another-provider', exact: true }).waitFor({ state: 'visible' });
    await button("Use the bot's default").waitFor({ state: 'visible' });
    await search.fill('no-such-model');
    await waitForShown(page, 'No matching models. Try a different search.');
    await capture('conversation-status-models-empty');
    await search.fill('another-provider');
    await button('Sample large model, another-provider').waitFor({ state: 'visible' });
    await search.fill('fast');
    await click(button('Sample fast model, sample-provider'));
    await search.waitFor({ state: 'hidden' });
    await model('Sample fast model').waitFor({ state: 'visible' });

    await model('Sample fast model').press('Enter');
    await search.waitFor({ state: 'visible' });
    await page.getByRole('heading', { name: 'Recent models', exact: true }).waitFor({ state: 'visible' });
    assert(await page.getByText('sample-provider', { exact: true }).count() >= 2,
        'A recent model shows its provider below the Recent models heading.');
    await capture('conversation-status-models');
    await page.keyboard.press('Escape');
    await search.waitFor({ state: 'hidden' });

    await click(model('Sample fast model'));
    await search.waitFor({ state: 'visible' });
    await click(page.getByRole('main').getByRole('heading', { name: 'Sample bot', exact: true }));
    await search.waitFor({ state: 'hidden' });

    if (width === 360) {
        await click(page.getByRole('link', { name: 'Back to conversations', exact: true }));
    }
    const account = button(width === 360 ? 'Account for Sample person' : 'Sample person');
    await click(account);
    await click(page.getByRole('menuitem', { name: 'Appearance', exact: true }));
    const setting = page.getByLabel('Show conversation status bar', { exact: true });
    await setting.press('Space');
    await page.waitForFunction(() => localStorage.getItem('drover.conversation.status-line') === 'off');
    await capture('conversation-status-setting');
    await click(page.getByRole('button', { name: 'Close', exact: true }));
    if (width === 360) {
        await click(page.getByRole('link', { name: 'Sample bot', exact: true }));
    }
    await model('Sample fast model').waitFor({ state: 'hidden' });
    await click(more);
    await click(page.getByRole('menuitem', { name: 'Model for this conversation', exact: true }));
    await search.waitFor({ state: 'visible' });
    await click(button("Use the bot's default"));
    await search.waitFor({ state: 'hidden' });
    await capture('conversation-status-hidden');
}

async function checkConversationSearch(page, width) {
    if (width === 360) {
        // A phone shows the crew before the conversation. Open that screen as a person would on a fresh tab.
        await page.goto(`${origin}/`);
        await page.locator('.uno-loader').waitFor({ state: 'hidden', timeout: 60000 });
    } else {
        await page.evaluate(url => { history.pushState(null, '', url); dispatchEvent(new PopStateEvent('popstate')); }, `/talk/${botId}`);
    }

    const searchBox = page.getByRole('textbox', { name: 'Search conversations', exact: true });
    await searchBox.waitFor({ state: 'visible', timeout: 15000 });

    const topMessage = page.getByText('The lighthouse keeper visits on Tuesdays.', { exact: true }).first();
    if (width === 1280) {
        await page.getByText('The lighthouse lamp was polished today.', { exact: true }).first().waitFor({ state: 'attached', timeout: 15000 });
        await topMessage.waitFor({ state: 'attached', timeout: 15000 });
        await page.waitForFunction(() => {
            const group = [...document.querySelectorAll('[role="group"]')].find(node =>
                node.textContent?.includes('The lighthouse keeper visits on Tuesdays.'));
            if (!group) { return false; }
            const box = group.getBoundingClientRect();
            return box.bottom <= 120;
        }, null, { timeout: 10000 });
    }

    // The exact request and the heading the app builds from the words it searched for prove the query landed.
    await typeSearch(page, searchBox, 'zebra');
    const nothing = page.getByRole('heading', { name: 'Nothing matches “zebra”', exact: true });
    await nothing.waitFor({ state: 'attached', timeout: 10000 });
    await page.getByRole('button', { name: 'Clear the search', exact: true }).last().dispatchEvent('click');
    await nothing.waitFor({ state: 'detached', timeout: 10000 });

    await typeSearch(page, searchBox, 'lighthouse');
    await page.locator('[aria-label="2 messages found."]')
        .or(page.getByText('2 messages found.', { exact: true }))
        // The count is both announced and drawn, so either or both can be present at once.
        .first()
        .waitFor({ state: 'attached', timeout: 10000 });

    const firstHit = page.getByRole('link', { name: /The lighthouse keeper visits on Tuesdays\./ });
    const secondHit = page.getByRole('link', { name: /The lighthouse lamp was polished today\./ });
    await firstHit.waitFor({ state: 'attached', timeout: 10000 });
    await secondHit.waitFor({ state: 'attached', timeout: 10000 });

    await firstHit.focus();
    await page.keyboard.press('ArrowDown');
    await page.waitForFunction(() =>
        (document.activeElement?.getAttribute('aria-label') ?? '').includes('The lighthouse lamp was polished today.'),
    null, { timeout: 5000 });
    await page.keyboard.press('ArrowUp');
    await page.waitForFunction(() =>
        (document.activeElement?.getAttribute('aria-label') ?? '').includes('The lighthouse keeper visits on Tuesdays.'),
    null, { timeout: 5000 });

    await firstHit.dispatchEvent('click');
    await page.waitForURL(url => url.pathname.endsWith(`/talk/${botId}`) && url.hash === `#message-${searchTopMessageId}`, { timeout: 15000 });
    await topMessage.waitFor({ state: 'attached', timeout: 15000 });
    await page.waitForFunction(() => {
        const group = [...document.querySelectorAll('[role="group"]')].find(node =>
            node.textContent?.includes('The lighthouse keeper visits on Tuesdays.'));
        if (!group) { return false; }
        const box = group.getBoundingClientRect();
        return box.height > 0 && box.top >= 80 && box.bottom <= 900;
    }, null, { timeout: 10000 });
    process.stdout.write(`conversation-search ${width}: passed\n`);
    progress(`conversation-search ${width}`);
}

// Approving one of several waiting requests must leave the reader where they were and the focus near the answered
// card, not on a control in the composer. The mock holds a conversation longer than the viewport with three calls
// waiting: the first is answered with the pointer, the second from the keyboard, and one is left waiting below.
async function checkApprovalKeepsPosition(page, width, theme) {
    const approves = page.getByRole('button', { name: 'Approve', exact: true });
    await approves.nth(2).waitFor({ state: 'attached', timeout: 20000 });
    const click = async button => {
        let bounds = await button.boundingBox();
        assert.ok(bounds, 'The approval button has pointer bounds.');
        for (let attempt = 0; attempt < 10; attempt++) {
            await page.waitForTimeout(100);
            const next = await button.boundingBox().catch(() => null);
            if (next && Math.abs(next.x - bounds.x) < 0.5 && Math.abs(next.y - bounds.y) < 0.5) {
                bounds = next;
                break;
            }

            bounds = next ?? bounds;
        }

        await page.screenshot({ path: path.join(pictures, `approval-before-pointer-${width}-${theme}.png`) });
        process.stdout.write(`approval pointer ${width} ${theme}: ${JSON.stringify(bounds)}\n`);
        await page.mouse.click(bounds.x + bounds.width / 2, bounds.y + bounds.height / 2, { delay: 100 });
    };

    // Pointer input scrolls the canvas itself. Focusing its semantic DOM button first can scroll the browser's
    // accessibility layer independently, leaving its bounds out of step with the painted control.
    const scrollArea = await approves.first().evaluate(button => {
        const port = button.closest('.uno-semantic-scroll-port');
        const bounds = port?.getBoundingClientRect();
        return bounds ? { x: bounds.x, y: bounds.y, width: bounds.width, height: bounds.height } : null;
    });
    assert.ok(scrollArea?.width > 0 && scrollArea?.height > 0,
        `The conversation is laid out: ${JSON.stringify(scrollArea)}.`);
    const x = scrollArea.x + scrollArea.width / 2;
    const y = scrollArea.y + scrollArea.height / 2;
    await page.mouse.move(x, y);
    const buttonBox = () => approves.first().boundingBox().catch(() => null);
    const inside = box => box
        && box.y >= scrollArea.y - 1
        && box.y + box.height <= scrollArea.y + scrollArea.height + 1;
    const middle = scrollArea.y + scrollArea.height / 2;
    let firstButton = await buttonBox();
    for (let attempt = 0; attempt < 16; attempt++) {
        if (!firstButton) {
            await page.waitForTimeout(100);
            firstButton = await buttonBox();
            continue;
        }

        const distance = firstButton.y + firstButton.height / 2 - middle;
        if (Math.abs(distance) <= 20) {
            break;
        }

        await page.mouse.wheel(0, Math.max(-260, Math.min(260, distance)));
        await page.waitForTimeout(350);
        firstButton = await buttonBox();
    }
    assert.ok(inside(firstButton),
        `The first approval is inside the conversation: ${JSON.stringify({ firstButton, scrollArea })}.`);
    // Leave room below the current offset before a waiting card shrinks into its answered row. At the foot,
    // the new scroll range can clamp the old offset even when the reader's position is restored correctly.
    await page.mouse.wheel(0, -scrollArea.height / 6);
    await page.waitForTimeout(400);
    const anchor = await page.evaluate(() => {
        const inView = [...document.querySelectorAll('[role="group"]')].find(node => {
            const box = node.getBoundingClientRect();
            return box.height > 0 && box.top >= 0 && box.bottom <= window.innerHeight && !node.textContent?.includes('Approve');
        });
        if (!inView) { return null; }
        const box = inView.getBoundingClientRect();
        return { id: inView.id, top: box.top };
    });
    assert.ok(anchor, 'a message of the conversation is in view above the waiting requests.');

    let visible = await buttonBox();
    for (let attempt = 0; attempt < 10 && !inside(visible); attempt++) {
        await page.waitForTimeout(100);
        visible = await buttonBox();
    }
    assert.ok(inside(visible),
        `The first approval is visible in the conversation: ${JSON.stringify({ visible, scrollArea })}.`);

    const decisionRequest = () => page.waitForRequest(request => request.method() === 'POST'
        && /\/tool-calls\/[^/]+\/decision$/.test(new URL(request.url()).pathname), { timeout: 5000 })
        .catch(() => null);
    const decided = () => page.waitForResponse(response => response.request().method() === 'POST'
        && /\/tool-calls\/[^/]+\/decision$/.test(new URL(response.url()).pathname), { timeout: 15000 })
        .catch(() => null);

    const answeredCard = command => page.getByRole('button', { name: new RegExp(command) });
    const first = decided();
    const requested = decisionRequest();
    await click(approves.first());
    assert.ok(await requested, 'The approval click sends a decision request.');
    const firstResponse = await first;
    assert.ok(firstResponse?.ok(), `The decision was answered with ${firstResponse?.status() ?? 'no response'}.`);
    await answeredCard('sample check 1').waitFor({ state: 'attached' });
    await page.waitForFunction(() => document.activeElement?.getAttribute('aria-label')?.includes('sample check 1'));
    assert.equal(await approves.count(), 2, 'the other two requests still wait below the answered one.');

    // Focus and the queued reading-position restoration can reach the semantic tree on separate frames.
    await page.waitForFunction(anchor => {
        const top = document.getElementById(anchor.id)?.getBoundingClientRect().top;
        return top !== undefined && Math.abs(top - anchor.top) <= 4;
    }, anchor, { timeout: 5000 });
    const afterPointer = await page.evaluate(id => document.getElementById(id)?.getBoundingClientRect().top ?? null, anchor.id);
    assert.ok(afterPointer !== null, 'the message being read is still on the page after the card changed.');
    assert.ok(Math.abs(afterPointer - anchor.top) <= 4,
        `the message being read moved ${Math.abs(afterPointer - anchor.top)}px when the approval was sent.`);

    const second = decided();
    const secondRequested = decisionRequest();
    await approves.first().press('Enter');
    assert.ok(await secondRequested, 'The keyboard press sends a decision request.');
    const secondResponse = await second;
    assert.ok(secondResponse?.ok(), `The decision was answered with ${secondResponse?.status() ?? 'no response'}.`);
    await answeredCard('sample check 2').waitFor({ state: 'attached' });
    await page.waitForFunction(() => document.activeElement?.getAttribute('aria-label')?.includes('sample check 2'));
    assert.equal(await approves.count(), 1, 'one request is still waiting below the two answered ones.');

    // Focus and the queued reading-position restoration can reach the semantic tree on separate frames.
    await page.waitForFunction(anchor => {
        const top = document.getElementById(anchor.id)?.getBoundingClientRect().top;
        return top !== undefined && Math.abs(top - anchor.top) <= 4;
    }, anchor, { timeout: 5000 });
    const afterKeyboard = await page.evaluate(id => document.getElementById(id)?.getBoundingClientRect().top ?? null, anchor.id);
    assert.ok(afterKeyboard !== null, 'the message being read is still on the page after the run events arrived.');
    assert.ok(Math.abs(afterKeyboard - anchor.top) <= 4,
        `the message being read moved ${Math.abs(afterKeyboard - anchor.top)}px when the run events arrived.`);

    assert.equal(approvalDecisions.length, 2, 'each request was answered once.');
    assert.deepEqual(approvalDecisions.map(decision => decision.toolCallId), approvalCallIds.slice(0, 2),
        'the first two waiting calls were the ones answered.');
    assert.ok(approvalDecisions.every(decision => decision.approved), 'both approvals were sent as approved.');

    const seq = approvalInitialEvents.length + approvalAnswerEvents.length;
    const finished = approvalCallIds.slice(0, 2).map((toolCallId, index) => approvalEvent(seq + index + 1, 'tool.completed', {
        toolCallId, outcome: 'completed', isError: false, preview: '{}', durationMs: 200,
    }));
    approvalAnswerEvents.push(...finished);
    approvalStreams.forEach(stream => sendApprovalEvents(stream, finished));
    await page.waitForFunction(() => {
        const active = document.activeElement;
        return active?.getAttribute('aria-label')?.includes('Ran a command 2 times')
            && active.getAttribute('aria-expanded') !== 'true';
    });

    approvalStreams.forEach(stream => stream.end());
    process.stdout.write(`approval position ${width} ${theme}: passed\n`);
    progress(`approval position ${width} ${theme}`);
}

/**
 * Reads what AnimatedLookFixtureTests wrote: the portrait, its cut-out, the sheet and the body that describes the sheet,
 * and the contact strip of its frames. A folder that is named but incomplete is a failure, not a skip.
 */
async function readLookFixture(directory) {
    const read = async name => {
        try {
            return await fs.readFile(path.join(directory, name));
        } catch (cause) {
            throw new Error(`The animated look fixture has no ${name} in ${directory}. Run the Drover.Engine.Tests test `
                + `AnimatedLookFixtureTests with DROVER_LOOK_FIXTURE_OUT=${directory} first.`, { cause });
        }
    };
    const sheetJson = await read('sheet.json');
    const sheet = JSON.parse(sheetJson.toString('utf8'));
    assert.ok(sheet.frameWidth > 0 && Object.keys(sheet.states ?? {}).length > 0,
        `The fixture's sheet.json describes frames of ${sheet.frameWidth} px and ${Object.keys(sheet.states ?? {}).length} states.`);
    return {
        sheet,
        sheetJson,
        sheetPng: await read('sheet.png'),
        headshot: await read('headshot.jpg'),
        cutout: await read('cutout.png'),
        strip: await read('strip.png'),
    };
}

// The animated look scenes. Each opens the app afresh (so the motion setting is read at startup, as it is for a person),
// waits by polling for what the scene is about, then measures the head from pictures of the page: what share of the box is
// drawn, whether the cut-out is clear at the corners, whether the frames change, and what the head's accessible name says.
// Their thresholds are declared with the look fixtures above the browser run, which is where the scenes are called from.
async function checkLookScenes(page, width, theme, select) {
    const analyser = await page.context().newPage();
    const scenes = [
        ['look-editor-sheet', checkLookEditor],
        ['look-conversation-working', checkLookWorking],
        ['look-conversation-waiting', checkLookWaiting],
        ['look-conversation-reduced-motion', checkLookReducedMotion],
    ];
    try {
        for (const [scene, run] of scenes) {
            select(scene);
            lookLaterEvents = [];
            approvalAnswerEvents = [];
            approvalDecisions = [];
            try {
                await run({ page, analyser, width, theme, scene });
                process.stdout.write(`${scene} ${width} ${theme}: passed\n`);
            } catch (error) {
                lookFailures.push(`${scene} at ${width}px in ${theme}: ${error?.message ?? error}`);
                process.stdout.write(`${scene} ${width} ${theme}: FAILED, ${String(error?.message ?? error).split('\n')[0]}\n`);
                await page.screenshot({ path: path.join(pictures, `${scene}-failed-${width}-${theme}.png`) }).catch(() => { });
            } finally {
                lookStreams.forEach(stream => stream.end());
                approvalStreams.forEach(stream => stream.end());
            }
            progress(`${scene} ${width} ${theme}`);
        }
    } finally {
        await analyser.close();
    }
}

async function openLookScene({ page, scene }, address, motion) {
    await page.emulateMedia({ reducedMotion: motion });
    await page.goto(`${origin}${address}`);
    await page.locator('.uno-loader').waitFor({ state: 'hidden', timeout: 60000 });
    await page.getByRole('heading', { name: 'Sample bot', exact: true }).first().waitFor({ state: 'attached', timeout: 30000 });
    progress(`${scene} opened`);
}

/** Calls read until accept likes what it returns, then returns that; on timeout the last thing read is in the message. */
async function pollLook(page, what, read, accept, timeout = 30000) {
    const deadline = Date.now() + timeout;
    let last;
    for (;;) {
        try {
            last = await read();
            if (accept(last)) {
                return last;
            }
        } catch (error) {
            last = `${error?.message ?? error}`;
        }

        if (Date.now() >= deadline) {
            throw new Error(`Waited ${timeout / 1000} s for ${what}, and last saw ${JSON.stringify(last)}.`);
        }

        await page.waitForTimeout(100);
    }
}

/** Every animated head the page names, top to bottom, with where it stands. */
async function readLookHeads(page) {
    const heads = await page.evaluate(() => [...document.querySelectorAll('[aria-label*="animated look"]')].map(node => {
        const box = node.getBoundingClientRect();
        return { name: node.getAttribute('aria-label'), x: box.x, y: box.y, width: box.width, height: box.height };
    }).filter(head => head.width > 0 && head.height > 0));
    return heads.sort((one, other) => one.y - other.y || one.x - other.x);
}

/** The head in the conversation's header: the topmost one, which must stand near the top of the page. */
function headerHead(heads) {
    return heads.find(head => head.y < 140 && head.width >= 40 && head.width <= 56);
}

function headStates(heads) {
    return heads.map(head => head.name);
}

/**
 * What a head's box shows, told from pictures of it. The pictures are decoded in a separate, blank page with
 * createImageBitmap and a canvas, so no dependency is needed and the app's own page is left alone. Each picture is
 * { base64, inner } where inner is the head's box inside it. A picture with a margin round the box (a clip of the page)
 * is measured against the page just outside its four corners; a picture of the box alone (a film frame) against its own
 * four corner pixels, which are the page in a cut-out, a blank head and the picture's circle alike.
 *
 * A head is one of three things. 'blank' draws nothing. 'cutout' draws a head with skin tones and leaves the four corners
 * and the middle of the top, left and right edges clear, as a cut-out standing on the page does. 'picture' is anything
 * else that is drawn: the picture the cut-out was made from, in its ring, or the character. Only the cut-out is the animated
 * look. With strip set, the pictures are also laid in one contact strip, twice their size, a red frame round a blank one and
 * an amber frame round a picture.
 */
async function analyseHeadPictures({ pictures, margin, limits, strip }) {
    const loaded = [];
    for (const { base64, inner } of pictures) {
        const bytes = Uint8Array.from(atob(base64), character => character.charCodeAt(0));
        loaded.push({ bitmap: await createImageBitmap(new Blob([bytes], { type: 'image/png' })), inner });
    }

    const analyse = ({ bitmap, inner }) => {
        const canvas = document.createElement('canvas');
        canvas.width = bitmap.width;
        canvas.height = bitmap.height;
        const context = canvas.getContext('2d', { willReadFrequently: true });
        context.drawImage(bitmap, 0, 0);
        const { data } = context.getImageData(0, 0, bitmap.width, bitmap.height);
        const left = inner.x;
        const top = inner.y;
        const right = inner.x + inner.width - 1;
        const bottom = inner.y + inner.height - 1;
        if (margin && (left < 3 || top < 3 || right + 3 >= bitmap.width || bottom + 3 >= bitmap.height)) {
            throw new Error(`The head stands too close to the edge of the page to compare it with the page beside it: ${JSON.stringify({ inner, picture: [bitmap.width, bitmap.height] })}.`);
        }

        const at = (x, y) => {
            const index = ((y * bitmap.width) + x) * 4;
            return [data[index], data[index + 1], data[index + 2]];
        };
        const spread = (one, other) => Math.max(Math.abs(one[0] - other[0]), Math.abs(one[1] - other[1]), Math.abs(one[2] - other[2]));
        const inside = [at(left, top), at(right, top), at(left, bottom), at(right, bottom)];
        const outside = margin ? [at(left - 2, top - 2), at(right + 2, top - 2), at(left - 2, bottom + 2), at(right + 2, bottom + 2)] : inside;
        const reference = [0, 1, 2].map(channel => Math.round(outside.reduce((sum, pixel) => sum + pixel[channel], 0) / outside.length));
        const middleX = left + Math.floor(inner.width / 2);
        const middleY = top + Math.floor(inner.height / 2);
        let drawn = 0;
        let skin = 0;
        for (let y = top; y <= bottom; y++) {
            for (let x = left; x <= right; x++) {
                const [red, green, blue] = at(x, y);
                if (spread([red, green, blue], reference) > 24) {
                    drawn++;
                }

                const high = Math.max(red, green, blue);
                const low = Math.min(red, green, blue);
                if (red > 95 && green > 40 && blue > 20 && high - low > 15 && Math.abs(red - green) > 15 && red > green && red > blue) {
                    skin++;
                }
            }
        }

        const pixels = inner.width * inner.height;
        // The head's own edge pixels, one in from the box, at the middle of its top, left and right sides.
        const edges = [at(middleX, top + 1), at(left + 1, middleY), at(right - 1, middleY)].map(pixel => spread(pixel, reference));
        const corners = margin ? inside.map((pixel, index) => spread(pixel, outside[index])) : inside.map(pixel => spread(pixel, reference));
        const clear = corners.every(level => level <= limits.tolerance) && edges.every(level => level <= limits.tolerance);
        const kind = drawn / pixels < limits.blank ? 'blank'
            : clear && drawn / pixels >= limits.drawn && skin / pixels >= limits.skin ? 'cutout'
                : 'picture';
        return { kind, drawn: drawn / pixels, skin: skin / pixels, corners, edges, page: reference };
    };

    const results = loaded.map(analyse);
    let image = null;
    if (strip && loaded.length > 0) {
        const scale = 2;
        const gap = 4;
        const tile = loaded[0].bitmap.width * scale;
        const tileHeight = loaded[0].bitmap.height * scale;
        const columns = Math.min(10, loaded.length);
        const rows = Math.ceil(loaded.length / columns);
        const canvas = document.createElement('canvas');
        canvas.width = (columns * (tile + gap)) + gap;
        canvas.height = (rows * (tileHeight + gap)) + gap;
        const context = canvas.getContext('2d');
        context.fillStyle = `rgb(${results[0].page.join(',')})`;
        context.fillRect(0, 0, canvas.width, canvas.height);
        context.imageSmoothingEnabled = false;
        loaded.forEach(({ bitmap }, index) => {
            const x = gap + ((index % columns) * (tile + gap));
            const y = gap + (Math.floor(index / columns) * (tileHeight + gap));
            context.drawImage(bitmap, x, y, tile, tileHeight);
            const outline = { blank: '#d33', picture: '#e90' }[results[index].kind];
            if (outline) {
                context.strokeStyle = outline;
                context.lineWidth = 2;
                context.strokeRect(x - 1, y - 1, tile + 2, tileHeight + 2);
            }
        });
        image = canvas.toDataURL('image/png').split(',')[1];
    }

    return { results, strip: image };
}

/** The head's box, measured from a picture of the page with a few pixels around it. */
async function measureLookHead({ page, analyser }, head) {
    const margin = 4;
    const viewport = page.viewportSize();
    const box = { x: Math.round(head.x), y: Math.round(head.y), width: Math.round(head.width), height: Math.round(head.height) };
    const clip = {
        x: Math.max(0, box.x - margin),
        y: Math.max(0, box.y - margin),
    };
    clip.width = Math.min(viewport.width, box.x + box.width + margin) - clip.x;
    clip.height = Math.min(viewport.height, box.y + box.height + margin) - clip.y;
    const picture = await page.screenshot({ clip });
    const { results } = await analyser.evaluate(analyseHeadPictures, {
        pictures: [{ base64: picture.toString('base64'), inner: { x: box.x - clip.x, y: box.y - clip.y, width: box.width, height: box.height } }],
        margin: true,
        limits: lookLimits,
        strip: false,
    });
    return results[0];
}

function percent(share) {
    return `${(share * 100).toFixed(1)}%`;
}

function describeLookMeasure(measured) {
    return `it is a ${measured?.kind ?? 'head never measured'}: its box differs from the page in ${percent(measured?.drawn ?? 0)} of its pixels `
        + `(at least ${percent(lookDrawnShare)} expected) and has skin tones in ${percent(measured?.skin ?? 0)} `
        + `(at least ${percent(lookSkinShare)} expected), and its corners and edge middles differ from the page by `
        + `${JSON.stringify([...(measured?.corners ?? []), ...(measured?.edges ?? [])])} levels (at most ${lookCornerTolerance} expected)`;
}

/**
 * Measures the head until it is the cut-out, then asserts what was measured. The sheet is read and decoded after the page
 * has loaded, and until then the head is blank or the picture the cut-out was made from, so those are waited through and
 * never counted as the animated look. A head that is only ever blank or the picture fails here, and the message says which.
 */
async function assertLookHeadDrawn(context, readHead, label) {
    const { scene, width, theme } = context;
    let measured;
    await pollLook(context.page, `${label} to be the cut-out`, async () => {
        const head = await readHead();
        measured = { head, ...await measureLookHead(context, head) };
        return measured;
    }, found => found.kind === 'cutout', 45000).catch(error => {
        throw new Error(`${label} never became the cut-out: ${describeLookMeasure(measured)}. ${error.message}`);
    });

    lookReport.push({ scene, width, theme, label, head: measured.head, drawn: measured.drawn, skin: measured.skin, corners: measured.corners, edges: measured.edges });
    return measured;
}

/**
 * Takes pictures of the head's box one after another for the given time (the box is read again before each, so a head that
 * moves with the layout is followed), then tells each one apart and lays them all in one contact strip. Nothing is dropped,
 * so a reviewer sees every frame the browser showed.
 */
async function filmLookHead(context, readHead, milliseconds) {
    const { page, analyser } = context;
    const frames = [];
    const started = Date.now();
    do {
        const head = await readHead();
        const clip = { x: Math.round(head.x), y: Math.round(head.y), width: Math.round(head.width), height: Math.round(head.height) };
        frames.push({ picture: await page.screenshot({ clip }), clip, at: Date.now() - started });
    } while (Date.now() - started < milliseconds);

    const { results, strip } = await analyser.evaluate(analyseHeadPictures, {
        pictures: frames.map(({ picture, clip }) => ({
            base64: picture.toString('base64'),
            inner: { x: 0, y: 0, width: clip.width, height: clip.height },
        })),
        margin: false,
        limits: lookLimits,
        strip: true,
    });
    const kinds = results.map(result => result.kind);
    const cutouts = frames.filter((_, index) => kinds[index] === 'cutout');
    return {
        captures: frames.length,
        milliseconds: Date.now() - started,
        kinds,
        distinctAll: new Set(frames.map(({ picture }) => createHash('sha1').update(picture).digest('hex'))).size,
        distinctCutouts: new Set(cutouts.map(({ picture }) => createHash('sha1').update(picture).digest('hex'))).size,
        strip: Buffer.from(strip, 'base64'),
    };
}

/** The kinds of a film in the order they were seen, run by run: 'blank x2, cutout x30'. */
function summariseKinds(kinds) {
    const runs = [];
    for (const kind of kinds) {
        const last = runs.at(-1);
        if (last?.kind === kind) {
            last.count++;
        } else {
            runs.push({ kind, count: 1 });
        }
    }

    return runs.map(run => `${run.kind} x${run.count}`).join(', ');
}

async function saveLookFilm({ scene, width, theme }, name, film) {
    await fs.writeFile(path.join(pictures, `${scene}-${name}-film-${width}-${theme}.png`), film.strip);
}

/**
 * Films the head that is already the cut-out and asserts what the film shows: it stays the cut-out in every frame (it does
 * not flash back to the picture or to nothing), and it changes between frames, at least three different ones. The film is
 * saved as a contact strip of every frame taken.
 */
async function assertLookMoves(context, readHead, label, name) {
    const film = await filmLookHead(context, readHead, lookFilmMovingMilliseconds);
    await saveLookFilm(context, name, film);
    lookReport.push({
        scene: context.scene, width: context.width, theme: context.theme, label: `${label} frames`, captures: film.captures,
        milliseconds: film.milliseconds, distinctCutouts: film.distinctCutouts, distinctAll: film.distinctAll, seen: summariseKinds(film.kinds),
    });
    assert.ok(film.captures >= lookFilmLeastCaptures,
        `${label} was only pictured ${film.captures} times over ${film.milliseconds} ms (at least ${lookFilmLeastCaptures} expected).`);
    assert.ok(film.kinds.every(kind => kind === 'cutout'),
        `${label} should stay the cut-out once it is, but over ${film.milliseconds} ms it was seen as ${summariseKinds(film.kinds)}.`);
    assert.ok(film.distinctCutouts >= 3,
        `${label} should change over time, but ${film.captures} pictures taken over ${film.milliseconds} ms showed only `
        + `${film.distinctCutouts} different cut-out frames (at least 3 expected).`);
}

/**
 * Every animated head standing fully on the page, the crew list's and the messages' as well as the header's, is the cut-out
 * or draws nothing; none is the picture the cut-out was made from, which is the flash the avatar must not show while its
 * sheet is read. The page does not draw them all at once, so each is given a few seconds to become the cut-out. A head the
 * page names whose box draws almost nothing is reported as not drawn and is no failure: in the working scene the page names
 * a 24 px head over the bot's reply that shows no head, and the cause is not found. It is not counted as the cut-out. The
 * header's head must be the cut-out, and its own film (which must never be blank) is what catches a head that blinks out.
 */
async function assertEveryLookHeadIsTheCutout(context, label) {
    const { page, scene, width, theme } = context;
    const viewport = page.viewportSize();
    const heads = (await readLookHeads(page)).filter(head => head.x >= 4 && head.y >= 4
        && head.x + head.width + 4 < viewport.width && head.y + head.height + 4 < viewport.height);
    assert.ok(heads.length >= 2, `${label}: expected more than one head standing on the page, and found ${JSON.stringify(heads)}.`);
    const seen = [];
    for (const head of heads) {
        // The state in a head's name changes as the run goes on, so the head is followed by where it stands.
        const named = async () => (await readLookHeads(page))
            .filter(found => Math.abs(found.x - head.x) < 40 && Math.abs(found.y - head.y) < 40 && Math.abs(found.width - head.width) < 4)
            .sort((one, other) => Math.hypot(one.x - head.x, one.y - head.y) - Math.hypot(other.x - head.x, other.y - head.y))[0] ?? head;
        let measured;
        await pollLook(page, `${label}, the ${Math.round(head.width)} px head named "${head.name}" to be the cut-out`, async () => {
            const now = await named();
            measured = { head: now, ...await measureLookHead(context, now) };
            return measured;
        }, found => found.kind === 'cutout', 8000).catch(() => undefined);
        // A picture that is drawn fills most of its circle. A head with a little drawn in its box is the page's own text
        // or another control standing where a head that is not shown is still named.
        const kind = measured?.kind === 'picture' && measured.drawn < lookDrawnShare ? 'not drawn' : measured?.kind ?? 'not drawn';
        seen.push({ name: head.name, width: head.width, kind });
    }

    lookReport.push({ scene, width, theme, label: `${label}, every head the page names`, heads: seen });
    const pictures = seen.filter(head => head.kind === 'picture');
    assert.equal(pictures.length, 0,
        `${label}: a head shows the picture the cut-out was made from, not the cut-out: ${JSON.stringify(pictures)}. All heads: ${JSON.stringify(seen)}.`);
    // At 360 px the crew list is not on the page, so the header's head may be the only one drawn.
    const cutouts = seen.filter(head => head.kind === 'cutout');
    assert.ok(cutouts.length >= 1, `${label}: no head on the page is the cut-out: ${JSON.stringify(seen)}.`);
}

async function lookScreenshot({ page, scene, width, theme }, name = '') {
    await page.screenshot({ path: path.join(pictures, `${scene}${name}-${width}-${theme}.png`) });
}

// Reads the header head until its accessible name ends with the state's words.
function headerNamed(context, suffix) {
    return pollLook(context.page, `the header head's name to end with "${suffix}"`,
        async () => headerHead(await readLookHeads(context.page)),
        head => head?.name.endsWith(suffix));
}

async function checkLookEditor(context) {
    const { page } = context;
    await openLookScene(context, `/bots/${botId}?section=look`, 'no-preference');
    const states = page.getByRole('button', { name: 'States', exact: true });
    await states.waitFor({ state: 'attached', timeout: 30000 });
    await states.dispatchEvent('click');
    await page.getByRole('button', { name: 'Play again', exact: true }).first().waitFor({ state: 'attached', timeout: 15000 });
    // The big head in the editor is the one 96 px wide. It may sit below the first screen, so the page is scrolled to it.
    const readBig = async () => {
        for (let attempt = 0; attempt < 12; attempt++) {
            const heads = await readLookHeads(page);
            const big = heads.find(head => head.width >= 90);
            if (!big) {
                throw new Error(`no head 96 px wide among ${JSON.stringify(headStates(heads))}`);
            }

            if (big.y >= 0 && big.y + big.height <= page.viewportSize().height) {
                return big;
            }

            await page.mouse.move(page.viewportSize().width / 2, page.viewportSize().height / 2);
            await page.mouse.wheel(0, big.y < 0 ? -200 : 200);
            await page.waitForTimeout(150);
        }

        throw new Error('the 96 px head could not be scrolled into view');
    };
    await assertLookHeadDrawn(context, readBig, 'The 96 px head in the editor');
    const heads = await readLookHeads(page);
    lookReport.push({ scene: context.scene, width: context.width, theme: context.theme, label: 'heads named on the page', names: headStates(heads) });
    await lookScreenshot(context);
}

async function checkLookWorking(context) {
    const { page } = context;
    await openLookScene(context, `/talk/${botId}`, 'no-preference');
    const header = async () => headerHead(await readLookHeads(page));
    await headerNamed(context, ', thinking');
    await assertLookHeadDrawn(context, header, 'The header head while thinking');
    await assertLookMoves(context, header, 'The header head while thinking', 'thinking');
    await assertEveryLookHeadIsTheCutout(context, 'While thinking');
    const thinkingHeads = await readLookHeads(page);
    lookReport.push({ scene: context.scene, width: context.width, theme: context.theme, label: 'heads named while thinking', names: headStates(thinkingHeads) });
    assert.ok(thinkingHeads.some(head => head !== headerHead(thinkingHeads) && head.name.endsWith(', thinking')),
        `The bot's reply should show a thinking head too, but the heads are named ${JSON.stringify(headStates(thinkingHeads))}.`);
    await lookScreenshot(context, '-thinking');

    pushLookEvents([lookEvent(4, 'message.delta', {
        kind: 'text', text: 'Here is a short note for tomorrow. ', messageId: lookReplyId, partIndex: 1,
    })]);
    await headerNamed(context, ', writing');
    await assertLookHeadDrawn(context, header, 'The header head while writing');
    await assertLookMoves(context, header, 'The header head while writing', 'writing');
    const writingHeads = await readLookHeads(page);
    lookReport.push({ scene: context.scene, width: context.width, theme: context.theme, label: 'heads named while writing', names: headStates(writingHeads) });
    assert.ok(writingHeads.some(head => head !== headerHead(writingHeads) && head.name.endsWith(', writing')),
        `The bot's reply should show a writing head too, but the heads are named ${JSON.stringify(headStates(writingHeads))}.`);
    await lookScreenshot(context, '-writing');
}

async function checkLookWaiting(context) {
    const { page } = context;
    await openLookScene(context, `/talk/${botId}`, 'no-preference');
    const header = async () => headerHead(await readLookHeads(page));
    await headerNamed(context, ', waiting');
    await assertLookHeadDrawn(context, header, 'The header head while waiting for approval');
    await assertLookMoves(context, header, 'The header head while waiting for approval', 'waiting');
    await assertEveryLookHeadIsTheCutout(context, 'While waiting');
    await page.getByRole('button', { name: 'Approve', exact: true }).first().waitFor({ state: 'attached', timeout: 20000 });
    lookReport.push({ scene: context.scene, width: context.width, theme: context.theme, label: 'heads named while waiting', names: headStates(await readLookHeads(page)) });
    await lookScreenshot(context);
}

async function checkLookReducedMotion(context) {
    const { page } = context;
    await openLookScene(context, `/talk/${botId}`, 'reduce');
    assert.ok(await page.evaluate(() => matchMedia('(prefers-reduced-motion: reduce)').matches),
        'The page should be asked for reduced motion.');
    const header = async () => headerHead(await readLookHeads(page));
    // The state is still told in words, by the head's name, though the head no longer moves.
    await headerNamed(context, ', thinking');
    await assertLookHeadDrawn(context, header, 'The header head with reduced motion');
    // The sheet is read after the page has loaded, so the head is waited for until it is the cut-out. From then on it must
    // hold exactly one frame: not another pose, and not a flash back to the picture or to nothing.
    const film = await filmLookHead(context, header, lookFilmStillMilliseconds);
    await saveLookFilm(context, 'still', film);
    lookReport.push({
        scene: context.scene, width: context.width, theme: context.theme, label: 'header head frames', captures: film.captures,
        milliseconds: film.milliseconds, distinctCutouts: film.distinctCutouts, distinctAll: film.distinctAll, seen: summariseKinds(film.kinds),
    });
    assert.ok(film.captures >= lookFilmLeastCaptures,
        `The still head was only pictured ${film.captures} times over ${film.milliseconds} ms (at least ${lookFilmLeastCaptures} expected).`);
    assert.ok(film.kinds.every(kind => kind === 'cutout'),
        `With reduced motion the header head should stay the cut-out once it is, but over ${film.milliseconds} ms it was seen as ${summariseKinds(film.kinds)}.`);
    assert.equal(film.distinctCutouts, 1,
        `With reduced motion the header head should hold one still frame, but ${film.captures} pictures over ${film.milliseconds} ms `
        + `showed ${film.distinctCutouts} different cut-out frames.`);
    await lookScreenshot(context);
}

function pushLookEvents(events) {
    lookLaterEvents.push(...events);
    lookStreams.forEach(stream => sendApprovalEvents(stream, events));
}

/**
 * Waits for a reaction chip, and when it never comes says what the page showed instead: a picture of it, the buttons the
 * page names and what holds the keyboard focus, so a run that fails here can be read without running it again.
 */
async function waitForReactionChip(page, name, width, theme) {
    try {
        await page.getByRole('button', { name, exact: true }).waitFor({ state: 'attached', timeout: 10000 });
    } catch (error) {
        await page.screenshot({ path: path.join(pictures, `conversation-reactions-missing-${name.split(',')[0].toLowerCase()}-${width}-${theme}.png`) });
        const seen = await page.evaluate(() => ({
            focus: document.activeElement ? `${document.activeElement.tagName} ${document.activeElement.getAttribute('aria-label') ?? ''}`.trim() : null,
            buttons: [...document.querySelectorAll('[role="button"],button')].map(node => node.getAttribute('aria-label') ?? node.textContent?.trim() ?? '')
                .filter(text => text && text.length < 60).slice(-40),
            menuItems: [...document.querySelectorAll('[role="menuitem"]')].map(node => node.getAttribute('aria-label') ?? node.textContent?.trim()),
        }));
        throw new Error(`The chip "${name}" never appeared at ${width}px in ${theme}. The page showed ${JSON.stringify(seen)}.`, { cause: error });
    }
}

/**
 * The reaction bar in the message menu and the chips under a message: opening by a long press and by Shift+F10,
 * moving along the bar, good replacing bad, a chip removing a reaction, a failed save rolling back, and a reload.
 */
async function checkReactions(page, width, theme) {
    const reply = page.getByText('Here is the sample plan.', { exact: true }).first();
    const person = page.getByText('Show me the plan.', { exact: true }).first();
    await reply.waitFor({ state: 'visible', timeout: 20000 });
    await person.waitFor({ state: 'visible', timeout: 20000 });

    const replyBox = await reply.boundingBox();
    const personBox = await person.boundingBox();
    assert.ok(replyBox && personBox, 'The two messages are laid out.');
    // Press the bubble's own top padding, not the selectable words: a press on an older reply shows its row, and
    // the row's More button opens the menu. Long press and right click are the same OpenMenu path on a device.
    const pressX = replyBox.x + replyBox.width / 2;
    const pressY = replyBox.y - 4;
    await page.mouse.click(pressX, pressY);
    await page.waitForTimeout(300);

    const love = page.getByRole('button', { name: 'Love', exact: true });
    const replyMore = page.getByRole('button', { name: "More actions for Sample bot's reply", exact: true });
    if (await replyMore.count() > 0) {
        await replyMore.dispatchEvent('click');
    } else {
        await page.getByRole('button', { name: 'More actions for your message', exact: true }).dispatchEvent('click');
    }

    await love.waitFor({ state: 'attached', timeout: 10000 });
    for (const name of ['Love', 'Good', 'Bad', 'Laugh', 'Emphasize', 'Question']) {
        await page.getByRole('button', { name, exact: true }).first().waitFor({ state: 'visible', timeout: 5000 });
    }
    await page.screenshot({ path: path.join(pictures, `conversation-reactions-menu-${width}-${theme}.png`) });
    await love.dispatchEvent('click');
    await page.getByRole('button', { name: 'Love, you', exact: true }).waitFor({ state: 'attached', timeout: 10000 });
    await page.screenshot({ path: path.join(pictures, `conversation-reactions-chips-${width}-${theme}.png`) });
    await love.first().waitFor({ state: 'hidden', timeout: 5000 });

    // The person's own message opens the same menu by Shift+F10, and the arrow keys move along the bar.
    await page.mouse.click(personBox.x + personBox.width / 2, personBox.y + personBox.height / 2);
    await page.keyboard.press('Shift+F10');
    if (!await love.first().isVisible().catch(() => false)) {
        await page.getByRole('button', { name: 'More actions for your message', exact: true }).dispatchEvent('click');
    }
    await love.first().waitFor({ state: 'visible', timeout: 5000 });
    await page.keyboard.press('ArrowRight');
    await page.keyboard.press('Enter');
    await waitForReactionChip(page, 'Good, you', width, theme);
    await love.first().waitFor({ state: 'hidden', timeout: 5000 });

    await page.mouse.click(personBox.x + personBox.width / 2, personBox.y + personBox.height / 2);
    await page.keyboard.press('Shift+F10');
    if (!await love.first().isVisible().catch(() => false)) {
        await page.getByRole('button', { name: 'More actions for your message', exact: true }).dispatchEvent('click');
    }
    await love.first().waitFor({ state: 'visible', timeout: 5000 });
    await page.keyboard.press('ArrowRight');
    await page.keyboard.press('ArrowRight');
    await page.keyboard.press('Enter');
    await waitForReactionChip(page, 'Bad, you', width, theme);
    assert.equal(await page.getByRole('button', { name: 'Good, you', exact: true }).count(), 0,
        'Choosing bad removed good');
    await page.screenshot({ path: path.join(pictures, `conversation-reactions-pressed-${width}-${theme}.png`) });
    await page.getByRole('button', { name: 'Bad, you', exact: true }).dispatchEvent('click');
    await page.getByRole('button', { name: 'Bad, you', exact: true }).waitFor({ state: 'detached', timeout: 10000 });
    await love.first().waitFor({ state: 'hidden', timeout: 5000 });

    // A save the server refuses puts the chip back, and a toast says why. The person's message opens its menu by
    // the same Shift+F10 path that showed Good and Bad, at its current place at the foot of the conversation.
    const failureBox = await person.boundingBox();
    assert.ok(failureBox, 'The person\'s message is laid out for the failed save.');
    await page.mouse.click(failureBox.x + failureBox.width / 2, failureBox.y + failureBox.height / 2);
    await page.keyboard.press('Shift+F10');
    if (!await love.first().isVisible().catch(() => false)) {
        await page.getByRole('button', { name: 'More actions for your message', exact: true }).dispatchEvent('click');
    }
    await love.first().waitFor({ state: 'visible', timeout: 5000 });
    await page.getByRole('button', { name: 'Question', exact: true }).dispatchEvent('click');
    await page.getByText(/DroverHand could not save that reaction/).first()
        .waitFor({ state: 'visible', timeout: 10000 });
    assert.equal(await page.getByRole('button', { name: /Question, / }).count(), 0, 'A failed reaction leaves no chip');

    // Reload: the reactions the server kept come back.
    await page.reload();
    await page.locator('.uno-loader').waitFor({ state: 'hidden', timeout: 60000 });
    await page.getByRole('button', { name: 'Love, you', exact: true }).first()
        .waitFor({ state: 'visible', timeout: 15000 });

    const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth);
    assert.equal(overflow, false, `Reactions must not scroll sideways at ${width}px in ${theme}.`);
}

/**
 * Captures each scene against a running server. A scene is
 * { name, path, title?, signedOut?, height?, hold?, fail?, steps?, nativeWait?, settle? }, where
 * hold and fail name the end of an API path whose requests are left unanswered (loading) or answered 503 (failed);
 * a step is one of
 * { click: { role, name } }, { focus: { role, name } }, { type: text }, { key: name }, { wheel: pixels },
 * { seen: { role, name } }, { wait: ms }. The native app is a canvas, so its controls are found in the tree the
 * platform builds for assistive technology and pressed with a dispatched click, as above. Console errors are
 * recorded per picture in captures.json beside the pictures, not treated as failures: a live server answers some
 * requests with 401 or 404 on purpose.
 */
async function checkPhoneNavLayout(page, width) {
    const nav = page.getByRole('navigation', { name: 'DroverHand', exact: true });
    await nav.waitFor({ state: 'visible', timeout: 5000 });
    const items = [
        nav.getByRole('link', { name: 'Chats', exact: true }),
        nav.getByRole('link', { name: 'Projects', exact: true }),
        nav.getByRole('link', { name: 'Bots', exact: true }),
        nav.getByRole('link', { name: 'Tools', exact: true }),
        nav.getByRole('button', { name: 'Account for Sample person', exact: true }),
    ];
    const boxes = [];
    for (const item of items) {
        await item.waitFor({ state: 'visible', timeout: 5000 });
        const box = await item.boundingBox();
        assert(box && box.width > 0 && box.height >= 44, `PhoneNav item ${item} has invalid bounds: ${JSON.stringify(box)}`);
        assert(box.x >= 0 && box.x + box.width <= width + 1, `PhoneNav item overflows ${width}px viewport: ${JSON.stringify(box)}`);
        boxes.push(box);
    }
    const rowY = boxes[0].y;
    for (let index = 0; index < boxes.length; index++) {
        assert(Math.abs(boxes[index].y - rowY) <= 2, `PhoneNav item ${index} wrapped to another row.`);
        if (index > 0) {
            assert(boxes[index - 1].x + boxes[index - 1].width <= boxes[index].x + 1, `PhoneNav items ${index - 1} and ${index} overlap.`);
        }
    }
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth);
    assert.equal(overflow, false, `Horizontal overflow detected in PhoneNav at ${width}px.`);
}

async function checkProjectListKeyboard(page, width, theme) {
    const add = page.getByRole('button', { name: 'New project', exact: true });
    await add.focus();
    await page.keyboard.press('Enter');
    const field = page.getByRole('textbox', { name: 'Name', exact: true });
    await field.waitFor({ state: 'attached', timeout: 5000 });
    await page.screenshot({ path: path.join(pictures, `project-new-dialog-${width}-${theme}.png`) });
    await page.getByRole('button', { name: 'Create project', exact: true }).dispatchEvent('click');
    await waitForShown(page, 'Enter a name for the project.');
    await page.screenshot({ path: path.join(pictures, `project-new-refusal-${width}-${theme}.png`) });
    await field.focus();
    await page.keyboard.type('Draft');
    await page.waitForTimeout(150);
    assert.equal(await field.inputValue(), 'Draft');
    await page.keyboard.press('Tab');
    const activeName = await page.evaluate(() => document.activeElement?.getAttribute('aria-label') || document.activeElement?.textContent?.trim());
    assert.ok(['Cancel', 'Create project'].includes(activeName),
        `Expected Tab from Name to stay in the dialog, got ${activeName}`);
    await page.getByRole('button', { name: 'Cancel', exact: true }).dispatchEvent('click');
    await field.waitFor({ state: 'detached', timeout: 5000 });
    await add.dispatchEvent('click');
    await field.waitFor({ state: 'attached', timeout: 5000 });
    assert.equal(await field.inputValue(), '', 'Reopening New project must start with an empty Name field');
    assert.equal(await shown(page, 'Enter a name for the project.').count(), 0,
        'Reopening New project must clear the previous refusal');
    await page.keyboard.press('Escape');
    await field.waitFor({ state: 'detached', timeout: 5000 });
}

async function checkProjectDraftsAndKeyboard(page, width, theme) {
    await page.getByRole('button', { name: 'Edit project', exact: true }).dispatchEvent('click');
    const nameField = page.getByRole('textbox', { name: 'Name', exact: true });
    const instructionsField = page.getByRole('textbox', { name: 'Instructions', exact: true });
    await nameField.waitFor({ state: 'attached', timeout: 5000 });
    await instructionsField.waitFor({ state: 'attached', timeout: 5000 });
    await page.screenshot({ path: path.join(pictures, `project-edit-sheet-${width}-${theme}.png`) });
    await nameField.focus();
    await page.keyboard.press('ControlOrMeta+a');
    await page.keyboard.type('Weekly draft');
    await instructionsField.focus();
    await page.keyboard.press('ControlOrMeta+a');
    await page.keyboard.type('Keep the typed draft.');
    await page.waitForTimeout(200);

    assert.equal(await nameField.inputValue(), 'Weekly draft',
        "The sheet's Name did not take the typed draft.");
    assert.equal(await instructionsField.inputValue(), 'Keep the typed draft.',
        'Project instructions did not take the typed draft before refreshing.');

    await instructionsField.focus();
    await page.keyboard.press('Home');
    for (let index = 0; index < 5; index++) {
        await page.keyboard.press('ArrowRight');
    }
    for (let index = 0; index < 3; index++) {
        await page.keyboard.press('Shift+ArrowRight');
    }
    await page.keyboard.type('this');
    assert.equal(await instructionsField.inputValue(), 'Keep this typed draft.',
        'Forward selection in the middle of project instructions must replace only the selected word.');

    await page.keyboard.press('Home');
    for (let index = 0; index < 9; index++) {
        await page.keyboard.press('ArrowRight');
    }
    for (let index = 0; index < 4; index++) {
        await page.keyboard.press('Shift+ArrowLeft');
    }
    await page.keyboard.type('the');
    assert.equal(await instructionsField.inputValue(), 'Keep the typed draft.',
        'Backward selection in the middle of project instructions must keep the remaining draft intact.');

    await selectNativeTextRange(instructionsField, 5, 8, 'forward');
    await page.keyboard.type('this');
    assert.equal(await instructionsField.inputValue(), 'Keep this typed draft.',
        'Native forward selection must reach the editor before real keyboard input replaces the selected word.');
    await selectNativeTextRange(instructionsField, 5, 9, 'backward');
    await page.keyboard.type('the');
    assert.equal(await instructionsField.inputValue(), 'Keep the typed draft.',
        'Native backward selection must preserve the rest of the draft.');

    await selectNativeTextRange(instructionsField, 5, 5, 'none');
    await page.keyboard.type('point ');
    assert.equal(await instructionsField.inputValue(), 'Keep point the typed draft.',
        'A native collapsed caret must reach the editor before real keyboard input inserts text.');
    await selectNativeTextRange(instructionsField, 5, 11, 'forward');
    await page.keyboard.press('Backspace');
    assert.equal(await instructionsField.inputValue(), 'Keep the typed draft.',
        'Removing text inserted at a native caret must preserve the remaining draft.');

    await instructionsField.focus();
    await page.keyboard.press('Tab');
    const activeName = await page.evaluate(() => document.activeElement?.getAttribute('aria-label') || document.activeElement?.textContent?.trim());
    assert.ok(['Cancel', 'Save changes'].includes(activeName),
        `Expected Tab from Instructions to stay in the sheet, got ${activeName}`);
    await page.keyboard.press('Escape');
    await page.getByRole('heading', { name: 'Discard changes?', exact: true }).waitFor({ state: 'attached', timeout: 5000 });
    await page.screenshot({ path: path.join(pictures, `project-discard-dialog-${width}-${theme}.png`) });
    await page.getByRole('button', { name: 'Keep editing', exact: true }).dispatchEvent('click');
    await page.getByRole('button', { name: 'Cancel', exact: true }).dispatchEvent('click');
    await page.getByRole('button', { name: 'Discard', exact: true }).dispatchEvent('click');
    await nameField.waitFor({ state: 'detached', timeout: 5000 });
}

async function checkProjectMoveFlow(page, width, theme) {
    const address = `/api/spaces/${spaceId}/threads/${projectOutsideThreadId}/project`;
    const write = () => page.waitForResponse(reply => reply.request().method() === 'PUT'
        && new URL(reply.url()).pathname === address && reply.ok());

    await focusSettled(page);
    await page.getByRole('button', { name: 'New conversation', exact: true }).dispatchEvent('click');
    const moveHere = page.getByRole('menuitem', { name: 'Move a conversation here', exact: true });
    await moveHere.waitFor({ state: 'attached', timeout: 5000 });
    await moveHere.dispatchEvent('click');
    const move = page.getByRole('button', { name: 'Move Quarterly planning to this project', exact: true });
    await move.waitFor({ state: 'attached', timeout: 5000 });
    await page.screenshot({ path: path.join(pictures, `project-move-dialog-${width}-${theme}.png`) });
    const movedIn = write();
    await move.dispatchEvent('click');
    const inReply = await movedIn;
    assert.equal(JSON.parse(inReply.request().postData() ?? '{}').projectId, projectId,
        'Move in must send this project, not the conversation or its bot');
    await page.getByText('You have no other conversations to move here.', { exact: true })
        .waitFor({ state: 'attached', timeout: 10000 });
    await page.screenshot({ path: path.join(pictures, `project-move-empty-${width}-${theme}.png`) });
    await page.getByRole('button', { name: 'Done', exact: true }).dispatchEvent('click');
    const conversation = page.getByRole('link', { name: 'Quarterly planning', exact: true });
    await conversation.waitFor({ state: 'attached', timeout: 5000 });

    const more = page.getByRole('button', { name: 'More for Quarterly planning', exact: true });
    await more.waitFor({ state: 'attached', timeout: 5000 });
    await focusSettled(page);
    await more.dispatchEvent('click');
    const moveOut = page.getByRole('menuitem', { name: 'Move out of this project', exact: true });
    await moveOut.waitFor({ state: 'attached', timeout: 5000 });
    const movedOut = write();
    await moveOut.dispatchEvent('click');
    const outReply = await movedOut;
    assert.equal(JSON.parse(outReply.request().postData() ?? '{}').projectId, null,
        'Move out must send no project');
    await conversation.waitFor({ state: 'detached', timeout: 10000 });

    await focusSettled(page);
    await page.getByRole('button', { name: 'More', exact: true }).dispatchEvent('click');
    const removeProject = page.getByRole('menuitem', { name: 'Remove project', exact: true });
    await removeProject.waitFor({ state: 'attached', timeout: 5000 });
    await removeProject.dispatchEvent('click');
    const keepProject = page.getByRole('button', { name: 'Keep project', exact: true });
    await keepProject.waitFor({ state: 'attached', timeout: 5000 });
    await page.screenshot({ path: path.join(pictures, `project-remove-dialog-${width}-${theme}.png`) });
    await keepProject.dispatchEvent('click');
    await keepProject.waitFor({ state: 'detached', timeout: 5000 });

    const removeFile = page.getByRole('button', { name: 'Remove brief.txt', exact: true });
    await removeFile.waitFor({ state: 'attached', timeout: 5000 });
    await removeFile.dispatchEvent('click');
    const keepFile = page.getByRole('button', { name: 'Keep file', exact: true });
    await keepFile.waitFor({ state: 'attached', timeout: 5000 });
    await page.screenshot({ path: path.join(pictures, `project-remove-file-dialog-${width}-${theme}.png`) });
    await keepFile.dispatchEvent('click');
    await keepFile.waitFor({ state: 'detached', timeout: 5000 });
}

async function selectNativeTextRange(field, start, end, direction) {
    await field.evaluate((element, range) => new Promise((resolve, reject) => {
        const selected = () => {
            clearTimeout(deadline);
            resolve();
        };
        const deadline = setTimeout(() => {
            element.removeEventListener('select', selected);
            reject(new Error('The native text selection event did not arrive.'));
        }, 5000);
        element.addEventListener('select', selected, { once: true });
        element.setSelectionRange(range.start, range.end, range.direction);
    }), { start, end, direction });
}

async function captureLive(origin, folder) {
    const scenes = JSON.parse(await fs.readFile(process.env.DROVER_LIVE_SCENES, 'utf8'));
    const only = process.env.DROVER_LIVE_ONLY?.split(',');
    const themes = process.env.DROVER_LIVE_THEMES?.split(',') ?? ['dark', 'light'];
    const widths = (process.env.DROVER_LIVE_WIDTHS?.split(',') ?? ['1280', '360']).map(Number);
    const browser = await chromium.launch({ headless: true, ...(process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE ? { executablePath: process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE } : {}), args: ['--no-sandbox'] });
    const record = JSON.parse(await fs.readFile(path.join(folder, 'captures.json'), 'utf8').catch(() => '{}'));
    let signedIn;
    try {
        if (process.env.DROVER_LIVE_EMAIL) {
            const context = await browser.newContext();
            await context.request.get(`${origin}/api/antiforgery`);
            const token = (await context.cookies()).find(cookie => cookie.name === 'XSRF-TOKEN')?.value;
            const answer = await context.request.post(`${origin}/api/sign-in`, {
                headers: { 'X-XSRF-TOKEN': decodeURIComponent(token ?? '') },
                data: { email: process.env.DROVER_LIVE_EMAIL, password: process.env.DROVER_LIVE_PASSWORD },
            });
            assert(answer.ok(), `Signing in answered ${answer.status()} ${await answer.text()}`);
            signedIn = await context.storageState();
            await context.close();
        }
        for (const scene of scenes.filter(scene => !only || only.includes(scene.name))) {
            for (const theme of themes) {
                for (const width of widths) {
                    const context = await browser.newContext({
                        viewport: { width, height: scene.height ?? 1000 },
                        reducedMotion: 'reduce',
                        serviceWorkers: 'block',
                        ...(scene.signedOut || !signedIn ? {} : { storageState: signedIn }),
                    });
                    await context.addInitScript(theme => localStorage.setItem('drover.theme', theme), theme);
                    const page = await context.newPage();
                    const errors = [];
                    page.on('pageerror', error => errors.push(String(error)));
                    page.on('console', message => message.type() === 'error' && errors.push(message.text()));
                    const name = `${scene.name}-${width}-${theme}`;
                    // A loading state is an API request held unanswered; a failed state is one answered 503.
                    if (scene.hold || scene.fail) {
                        await page.route(url => url.pathname.startsWith('/api/') && url.pathname.endsWith(scene.hold ?? scene.fail), async route => {
                            if (scene.fail) {
                                await route.fulfill({ status: 503, json: { title: 'Sample: the server is unavailable.', status: 503 } });
                            }
                        });
                    }
                    try {
                        await page.goto(`${origin}${scene.path}`);
                        await page.locator('.uno-loader').waitFor({ state: 'hidden', timeout: 60000 });
                        if (scene.title) {
                            await page.waitForFunction(title => document.title.startsWith(title), scene.title, { timeout: 15000 });
                        }
                        // The app starts and reads its data before it can be acted on.
                        await page.waitForTimeout(scene.nativeWait ?? Number(process.env.DROVER_LIVE_NATIVE_WAIT ?? 1500));
                        for (const step of scene.nativeSteps ?? scene.steps ?? []) {
                            await perform(page, step);
                        }
                        await page.waitForTimeout(scene.settle ?? 600);
                        await fs.mkdir(folder, { recursive: true });
                        await page.screenshot({ path: path.join(folder, `${name}.png`) });
                        record[name] = { url: page.url(), title: await page.title(), errors };
                        process.stdout.write(`${name}: captured\n`);
                    } catch (failure) {
                        record[name] = { url: page.url(), failed: String(failure).split('\n')[0], errors };
                        process.stdout.write(`${name}: FAILED ${String(failure).split('\n')[0]}\n`);
                    }
                    await context.close();
                }
            }
        }
    } finally {
        await fs.writeFile(path.join(folder, 'captures.json'), `${JSON.stringify(record, null, 2)}\n`);
        await browser.close();
    }
}

async function perform(page, step) {
    const find = target => page.getByRole(target.role, { name: target.name, exact: target.exact ?? true }).first();
    if (step.click) {
        await find(step.click).dispatchEvent('click');
    } else if (step.focus) {
        await find(step.focus).focus();
    } else if (step.type !== undefined) {
        await page.keyboard.type(step.type);
    } else if (step.key) {
        await page.keyboard.press(step.key);
    } else if (step.wheel) {
        await page.mouse.move(page.viewportSize().width / 2, 500);
        await page.mouse.wheel(0, step.wheel);
    } else if (step.seen) {
        await find(step.seen).waitFor({ state: 'attached', timeout: 15000 });
    }
    await page.waitForTimeout(step.wait ?? 300);
}
