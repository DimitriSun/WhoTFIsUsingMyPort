// Download .NET 8 SDK zip using Node's OpenSSL stack (bypasses broken Schannel).
const https = require('https');
const fs = require('fs');
const path = require('path');

function get(url) {
  return new Promise((resolve, reject) => {
    https.get(url, { timeout: 600000 }, (r) => {
      if (r.statusCode >= 300 && r.statusCode < 400 && r.headers.location) {
        https.get(r.headers.location, { timeout: 600000 }, (r2) => {
          if (r2.statusCode >= 400) return reject(new Error('HTTP ' + r2.statusCode + ' ' + url));
          const chunks = [];
          r2.on('data', (c) => chunks.push(c));
          r2.on('end', () => resolve(Buffer.concat(chunks)));
        }).on('error', reject);
        return;
      }
      if (r.statusCode >= 400) return reject(new Error('HTTP ' + r.statusCode + ' ' + url));
      const chunks = [];
      r.on('data', (c) => chunks.push(c));
      r.on('end', () => resolve(Buffer.concat(chunks)));
    }).on('error', reject);
  });
}

(async () => {
  const root = process.argv[2];
  const meta = JSON.parse((await get('https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/8.0/releases.json')).toString());
  const sdkVer = meta['latest-sdk'];
  const rel = (meta['releases'] || []).find((r) => r.sdk && r.sdk.version === sdkVer);
  let url = null;
  if (rel) {
    const f = (rel.sdk.files || []).find((x) => x.name === 'dotnet-sdk-' + sdkVer + '-win-x64.zip');
    if (f) url = f.url;
  }
  if (!url) url = 'https://builds.dotnet.microsoft.com/dotnet/Sdk/' + sdkVer + '/dotnet-sdk-' + sdkVer + '-win-x64.zip';
  console.log('SDK_VERSION', sdkVer);
  console.log('URL', url);
  const zip = path.join(root, 'sdk.zip');
  const buf = await get(url);
  fs.writeFileSync(zip, buf);
  console.log('ZIP_BYTES', buf.length);
  fs.writeFileSync(path.join(root, 'sdk.version.txt'), sdkVer);
})().catch((e) => { console.error('FAIL', e.message); process.exit(1); });
