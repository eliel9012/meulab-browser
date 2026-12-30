// Adds to Docker's default seccomp profile the calls Chromium's sandbox needs.
// Usage: node seccomp-chromium.js moby-default.json > seccomp-chromium.json
const NAMES = ['clone', 'unshare', 'setns', 'chroot'];
function patch(profile) {
  if (!Array.isArray(profile.syscalls)) throw new Error('not a seccomp profile');
  return { ...profile, syscalls: [...profile.syscalls, { names: NAMES, action: 'SCMP_ACT_ALLOW' }] };
}
if (require.main === module) console.log(JSON.stringify(patch(JSON.parse(require('fs').readFileSync(process.argv[2], 'utf8'))), null, 2));
module.exports = { patch };
