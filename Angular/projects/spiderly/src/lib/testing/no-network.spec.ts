// The host-resolver rule of karma.conf.js, which keeps every spec small. Chrome takes the name below
// for this machine, so without the rule Karma's own server answers, on a box with no internet too.
describe('a spec that calls a host other than localhost', () => {
  it('fails', async () => {
    const server = `http://other.localhost:${window.location.port}/`;
    await expectAsync(fetch(server, { mode: 'no-cors' })).toBeRejectedWithError(TypeError);
  });
});
