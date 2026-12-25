// A Karma reporter that writes the time of each spec to the file that KARMA_TEST_TIMES_FILE names,
// as `{ "tests": [{ "id", "seconds" }] }`. run.mjs names the file and reads it (times.mjs). A
// spec's id is its full name as Jasmine gives it: its describe blocks and its own name, with a
// space between. A skipped spec did not run, so it is left out.
//
// A karma.conf adds it only when the variable is set (`testTimesReporter`).

const fs = require("node:fs");

const KARMA_TEST_TIMES_FILE_VARIABLE = "KARMA_TEST_TIMES_FILE";

function TestTimesReporter() {
  const tests = [];
  this.onSpecComplete = (_browser, result) => {
    if (result.skipped || result.disabled || result.pending) return;
    tests.push({ id: [...result.suite, result.description].join(" "), seconds: result.time / 1000 });
  };
  this.onRunComplete = () => {
    fs.writeFileSync(process.env[KARMA_TEST_TIMES_FILE_VARIABLE], `${JSON.stringify({ tests })}\n`);
  };
}

/**
 * The plugin and reporter name to add to a karma.conf when `env` names the file, or null: `{ plugin, name }`.
 */
function testTimesReporter(env = process.env) {
  return env[KARMA_TEST_TIMES_FILE_VARIABLE] ? { plugin: { "reporter:test-times": ["type", TestTimesReporter] }, name: "test-times" } : null;
}

module.exports = { testTimesReporter, KARMA_TEST_TIMES_FILE_VARIABLE };
