// The host-resolver rule of karma.conf.js, which keeps every spec small.
describe('a spec that calls a real host', () => {
  it('fails', async () => {
    await expectAsync(fetch('https://example.com/', { mode: 'no-cors' })).toBeRejectedWithError(TypeError);
  });
});
