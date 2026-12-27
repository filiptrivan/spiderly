// Karma configuration for the `spiderly` Angular library unit tests.
// See https://karma-runner.github.io/6.4/config/configuration-file.html

// Every spec is small (umbrella ADR 0317 decision 7), so it does no I/O: a page has no file and no process, and Chrome
// resolves no host but localhost, where Karma serves the specs. A spec answers a request with HttpTestingController.
// Pinned by src/lib/testing/no-network.spec.ts. Spiderly.Shared.Tests/AngularSpecSizeTests.cs refuses a size mark in a
// spec's name.
const NO_NETWORK = '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE localhost';

module.exports = function (config) {
  // The time of each spec, kept when tools/test-times/run.mjs runs the tests to keep them.
  const testTimes = require('../../../tools/test-times/karma-reporter.cjs').testTimesReporter();
  config.set({
    frameworks: ['jasmine', '@angular-devkit/build-angular'],
    plugins: [
      require('karma-jasmine'),
      require('karma-chrome-launcher'),
      require('karma-jasmine-html-reporter'),
      require('karma-coverage'),
      require('@angular-devkit/build-angular/plugins/karma'),
      ...(testTimes ? [testTimes.plugin] : []),
    ],
    client: {
      clearContext: false, // leave Jasmine Spec Runner output visible in browser
    },
    jasmineHtmlReporter: {
      suppressAll: true, // removes the duplicated traces
    },
    coverageReporter: {
      dir: require('path').join(__dirname, '../../coverage/spiderly'),
      subdir: '.',
      reporters: [{ type: 'html' }, { type: 'text-summary' }],
    },
    reporters: ['progress', 'kjhtml', ...(testTimes ? [testTimes.name] : [])],
    browsers: ['ChromeNoNetwork'],
    // CI runs on a headless runner where Chrome's sandbox is unavailable; the
    // `Unit Tests (Angular)` job selects this launcher via --browsers.
    customLaunchers: {
      ChromeNoNetwork: { base: 'Chrome', flags: [NO_NETWORK] },
      ChromeHeadlessNoSandbox: {
        base: 'ChromeHeadless',
        flags: ['--no-sandbox', '--disable-gpu', NO_NETWORK],
      },
    },
  });
};
