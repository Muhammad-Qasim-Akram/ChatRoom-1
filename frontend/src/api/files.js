import api from './api';
import { createSHA256 } from 'hash-wasm';

// ---- file upload / download API ----
// The browser uploads each part DIRECTLY to storage (presigned url); the API only
// mints urls and finishes the multipart upload. Files never pass through the API.

export const initFile = (data) => api.post('/files/init', data).then(r => r.data);
export const getFileParts = (id) => api.get(`/files/${id}/parts`).then(r => r.data);
export const completeFile = (id, parts) => api.post(`/files/${id}/complete`, { parts }).then(r => r.data);
export const abortFile = (id) => api.post(`/files/${id}/abort`, {}).then(r => r.data);
export const getDownloadUrl = (id) => api.get(`/files/${id}/download`).then(r => r.data);
export const getThumbnailUrl = (id) => api.get(`/files/${id}/thumbnail`).then(r => r.data);

// Files under this size skip hashing (and are never dedup targets). Keep in sync
// with Storage:Limits:MinHashSkipBytes on the server (default 512 KB).
const MIN_HASH = 512 * 1024;

// Phase 3: client-side "Standard" compression. Resize longest side to <=1600px,
// re-encode WebP q0.8 (JPEG fallback), which also strips EXIF/GPS. Skips animated
// GIF, non-images, and images already under 200 KB.
export async function compressImage(file) {
  if (!file.type || !file.type.startsWith('image/')) return { file, changed: false };
  if (file.type === 'image/gif') return { file, changed: false };
  if (file.size < 200 * 1024) return { file, changed: false };

  const bitmap = await createImageBitmap(file);
  const maxSide = 1600;
  const scale = Math.min(1, maxSide / Math.max(bitmap.width, bitmap.height));
  const w = Math.max(1, Math.round(bitmap.width * scale));
  const h = Math.max(1, Math.round(bitmap.height * scale));

  const canvas = document.createElement('canvas');
  canvas.width = w;
  canvas.height = h;
  canvas.getContext('2d').drawImage(bitmap, 0, 0, w, h);
  bitmap.close && bitmap.close();

  let blob = await new Promise(res => canvas.toBlob(res, 'image/webp', 0.8));
  if (!blob || blob.type !== 'image/webp') {
    blob = await new Promise(res => canvas.toBlob(res, 'image/jpeg', 0.8));
  }
  const ext = blob && blob.type === 'image/webp' ? '.webp' : '.jpg';
  const name = file.name.replace(/\.[^.]+$/, '') + ext;
  const out = new File([blob], name, { type: (blob && blob.type) || 'image/jpeg' });
  return { file: out, changed: true, origSize: file.size, finalSize: out.size };
}

// SHA-256 of a small blob (used for the possession proof ranges).
async function sha256Hex(blob) {
  const h = await createSHA256();
  h.init();
  h.update(new Uint8Array(await blob.arrayBuffer()));
  return h.digest('hex');
}

// Stream-hash a file in a Web Worker. onProgress(0..1).
function hashFile(file, onProgress) {
  return new Promise((resolve, reject) => {
    const worker = new Worker(new URL('../workers/hash.worker.js', import.meta.url));
    worker.onmessage = (e) => {
      const d = e.data;
      if (d.type === 'progress') { onProgress && onProgress(d.progress); }
      else if (d.type === 'done') { worker.terminate(); resolve(d.sha256); }
      else if (d.type === 'error') { worker.terminate(); reject(new Error(d.error)); }
    };
    worker.onerror = () => { worker.terminate(); reject(new Error('hash worker error')); };
    worker.postMessage({ file });
  });
}

// PUT one part to a presigned url, retrying up to `attempts` times. Resolves with the ETag.
function putPart(url, blob, attempts = 3) {
  return new Promise((resolve, reject) => {
    const tryOnce = (left) => {
      const xhr = new XMLHttpRequest();
      xhr.open('PUT', url);
      xhr.onload = () => {
        if (xhr.status >= 200 && xhr.status < 300) {
          resolve(xhr.getResponseHeader('ETag') || '');
        } else if (left > 0) {
          tryOnce(left - 1);
        } else {
          reject(new Error(`part upload failed (${xhr.status})`));
        }
      };
      xhr.onerror = () => (left > 0 ? tryOnce(left - 1) : reject(new Error('part upload error')));
      xhr.send(blob);
    };
    tryOnce(attempts);
  });
}

// Run `worker` over `items` with at most `concurrency` in flight.
async function runPool(items, worker, concurrency = 3) {
  const results = new Array(items.length);
  let cursor = 0;
  async function next() {
    while (cursor < items.length) {
      const i = cursor++;
      results[i] = await worker(items[i], i);
    }
  }
  await Promise.all(Array.from({ length: Math.min(concurrency, items.length) }, next));
  return results;
}

// Upload a file (resumable, 8MB parts, 3 parallel, 3 retries).
// onProgress(fraction 0..1), onChecking(fraction 0..1) for the hash step.
// Returns { uploadId, fileId, dedup }. Throws if aborted or on failure.
export async function uploadFile(file, roomId, onProgress, signal, onChecking) {
  // Phase 2: hash large files so the server can dedup.
  let sha;
  if (file.size >= MIN_HASH) {
    sha = await hashFile(file, onChecking);
    if (signal && signal.aborted) throw new Error('aborted');
  }

  const init = await initFile({ name: file.name, size: file.size, mime: file.type, room_id: roomId, sha256: sha });

  // Dedup hit: prove possession of the challenged ranges, then it's ready to send.
  if (init.dedup) {
    const proofs = [];
    for (const r of init.ranges) {
      const hex = await sha256Hex(file.slice(r.offset, r.offset + r.length));
      proofs.push({ offset: r.offset, length: r.length, sha256: hex });
    }
    await api.post(`/files/${init.upload_id}/possession`, { proofs });
    return { uploadId: init.upload_id, fileId: init.file_id, dedup: true };
  }

  const partSize = init.part_size;
  const partCount = Math.max(1, Math.ceil(file.size / partSize));
  const urlByPart = {};
  init.parts.forEach(p => { urlByPart[p.part_number] = p.url; });

  // Resume: skip parts the server already has.
  const done = {};
  try {
    const existing = await getFileParts(init.upload_id);
    (existing.parts || []).forEach(p => { done[p.part_number] = p.etag; });
  } catch (e) { /* ignore resume probe failure */ }

  const missing = [];
  for (let i = 1; i <= partCount; i++) if (!done[i]) missing.push(i);

  const etags = { ...done };
  let loaded = Object.keys(done).length * partSize;
  const report = () => onProgress && onProgress(Math.min(1, loaded / file.size));

  await runPool(missing, async (partNumber) => {
    if (signal && signal.aborted) throw new Error('aborted');
    const start = (partNumber - 1) * partSize;
    const blob = file.slice(start, Math.min(start + partSize, file.size));
    const etag = await putPart(urlByPart[partNumber], blob, 3);
    etags[partNumber] = etag;
    loaded += blob.size;
    report();
  }, 3);

  report();
  const parts = Object.keys(etags)
    .map(n => ({ part_number: Number(n), etag: etags[n] }))
    .sort((a, b) => a.part_number - b.part_number);

  const doneResp = await completeFile(init.upload_id, parts);
  return { uploadId: init.upload_id, fileId: doneResp.file_id, status: doneResp.status, dedup: false };
}