// Streams the file through SHA-256 in a worker so the UI stays responsive.
// (Web Crypto can't stream; hash-wasm can.)
import { createSHA256 } from 'hash-wasm';

self.onmessage = async (e) => {
  const { file } = e.data as { file: File };
  try {
    const hasher = await createSHA256();
    hasher.init();
    const chunkSize = 2 * 1024 * 1024;
    for (let start = 0; start < file.size; start += chunkSize) {
      const buf = await file.slice(start, start + chunkSize).arrayBuffer();
      hasher.update(new Uint8Array(buf));
      self.postMessage({
        type: 'progress',
        progress: Math.min(1, (start + chunkSize) / file.size),
      });
    }
    self.postMessage({ type: 'done', sha256: hasher.digest('hex') });
  } catch (err: unknown) {
    self.postMessage({ type: 'error', error: String(err) });
  }
};
