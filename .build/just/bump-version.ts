// Bumps the semantic version in package.json, for `just bump <major|minor|patch|pre|release>`.
//
// major, minor and patch increment that part and reset the parts after it to 0. Any pre-release or
// build suffix is dropped, unless --pre <id> asks for a new pre-release of the bumped version:
//
//   2.0.1       major -> 3.0.0   minor -> 2.1.0   patch -> 2.0.2
//   2.1.0-rc.1  patch -> 2.1.1
//   2.0.1       minor --pre rc -> 2.1.0-rc.1
//
// pre moves to the next pre-release. A pre-release keeps its version and increments its number, or
// starts at 1 when --pre names a different identifier. A release starts a pre-release of the next
// patch, so it still sorts after the current version:
//
//   2.1.0-rc.1   pre -> 2.1.0-rc.2   pre --pre beta -> 2.1.0-beta.1
//   2.1.0-rc     pre -> 2.1.0-rc.1
//   2.0.1        pre -> 2.0.2-prerelease.1   pre --pre rc -> 2.0.2-rc.1
//
// release drops the pre-release suffix, keeping the version it was a pre-release of:
//
//   2.1.0-rc.2   release -> 2.1.0
//
// Only the "version" value is rewritten, in place, so the file keeps its own indentation, key order
// and line endings - re-serialising the JSON would reformat it.
//
//   bun bump-version.ts <major|minor|patch|pre|release> [package.json] [--pre <id>] [--dry-run]

import { readFileSync, writeFileSync } from "node:fs";

const parts = ["major", "minor", "patch", "pre", "release"] as const;
type Part = (typeof parts)[number];

const defaultPreId = "prerelease";

function fail(message: string): never {
	console.error(message);
	process.exit(1);
}

// Options are taken out first, so the positional arguments are whatever is left.
const args = process.argv.slice(2);
const positional: string[] = [];
let dryRun = false;
let preId: string | undefined;
for (let i = 0; i < args.length; i++) {
	const arg = args[i];
	if (arg === "--dry-run") {
		dryRun = true;
	} else if (arg === "--pre") {
		preId = args[++i];
		if (preId === undefined || preId.startsWith("--")) {
			fail("--pre needs a pre-release identifier, e.g. --pre rc.");
		}
	} else if (arg.startsWith("--pre=")) {
		preId = arg.slice("--pre=".length);
	} else if (arg.startsWith("--")) {
		fail(`Unknown option '${arg}'.`);
	} else {
		positional.push(arg);
	}
}

const [part, file = "package.json"] = positional;
if (!parts.includes(part as Part)) {
	fail(`Expected one of ${parts.join(", ")}, not '${part ?? ""}'.`);
}

// The identifier becomes `<id>.<n>`, so it must be valid semver pre-release text that does not end
// in a number of its own - `rc.1` would read back as identifier `rc`, number 1.
if (preId !== undefined && !/^[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*$/.test(preId)) {
	fail(`'${preId}' is not a valid pre-release identifier: use letters, digits, '-' and '.'.`);
}
if (preId !== undefined && /(?:^|\.)\d+$/.test(preId)) {
	fail(`'${preId}' ends in a number; the bump adds the number itself, e.g. --pre rc gives -rc.1.`);
}
if (preId !== undefined && part === "release") {
	fail("--pre cannot be combined with release, which removes the pre-release suffix.");
}

const text = readFileSync(file, "utf8");
const versionPattern = /("version"\s*:\s*")([^"]*)(")/;
const match = versionPattern.exec(text);
if (!match) {
	fail(`No "version" field in ${file}.`);
}

const current = match[2];
const semver = /^(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z.-]+))?(?:\+.*)?$/.exec(current);
if (!semver) {
	fail(`'${current}' in ${file} is not a major.minor.patch version.`);
}

let [major, minor, patch] = semver.slice(1, 4).map(Number);
const currentPre = semver[4];

// Splits `rc.2` into identifier `rc` and number 2; `rc` alone has no number.
function splitPre(pre: string): { id: string; number: number | undefined } {
	const numbered = /^(.+)\.(\d+)$/.exec(pre);
	return numbered ? { id: numbered[1], number: Number(numbered[2]) } : { id: pre, number: undefined };
}

let nextPre: string | undefined;
switch (part as Part) {
	case "major":
		[major, minor, patch] = [major + 1, 0, 0];
		break;
	case "minor":
		[minor, patch] = [minor + 1, 0];
		break;
	case "patch":
		patch += 1;
		break;
	case "pre":
		if (currentPre === undefined) {
			patch += 1;
			nextPre = `${preId ?? defaultPreId}.1`;
		} else {
			const { id, number } = splitPre(currentPre);
			const nextId = preId ?? id;
			nextPre = nextId === id ? `${id}.${(number ?? 0) + 1}` : `${nextId}.1`;
		}
		break;
	case "release":
		if (currentPre === undefined) {
			fail(`'${current}' in ${file} is not a pre-release, so there is nothing to release.`);
		}
		break;
}

// major, minor and patch start a pre-release of the bumped version only when asked to.
if ((part === "major" || part === "minor" || part === "patch") && preId !== undefined) {
	nextPre = `${preId}.1`;
}

const next = `${major}.${minor}.${patch}${nextPre === undefined ? "" : `-${nextPre}`}`;
if (dryRun) {
	console.log(`  ${file}: ${current} -> ${next} (dry run, nothing written)`);
	process.exit(0);
}

writeFileSync(file, text.replace(versionPattern, `$1${next}$3`));
console.log(`  ${file}: ${current} -> ${next}`);
