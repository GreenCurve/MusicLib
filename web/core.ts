import type { DeviceSettings, EffectiveState, StateEntry, StateFile, Track } from './types';

export const AUDIO_EXTENSIONS = new Set([
  '.mp3',
  '.flac',
  '.m4a',
  '.ogg',
  '.opus',
  '.wav',
  '.aac',
  '.wma',
]);

export const VIDEO_EXTENSIONS = new Set([
  '.mp4',
  '.mkv',
  '.webm',
  '.mov',
  '.avi',
]);

export const COVER_SIZE = 256;

const SETTINGS_KEY = 'musiclib:settings';
const OWN_STATE_KEY = 'musiclib:ownState';
const OTHER_STATES_KEY = 'musiclib:otherStates';
const TRACKS_KEY = 'musiclib:tracks';

export function getExtension(name: string): string {
  const idx = name.lastIndexOf('.');
  return idx >= 0 ? name.slice(idx).toLowerCase() : '';
}

export function isVideoFile(name: string): boolean {
  return VIDEO_EXTENSIONS.has(getExtension(name));
}

export function isMediaFile(name: string): boolean {
  const ext = getExtension(name);
  return AUDIO_EXTENSIONS.has(ext) || VIDEO_EXTENSIONS.has(ext);
}

/** Matches CoverArt.FrameTimeMs in MusicLib.Core/CoverArt.cs. */
export function frameTimeMs(durationMs: number): number {
  if (durationMs <= 0) return 1000;
  const t = Math.max(Math.floor(durationMs / 10), 1000);
  return t >= durationMs ? Math.floor(durationMs / 2) : t;
}

/** Computes streaming SHA-256 hex (lowercase) matching FileHasher.cs. */
export async function computeFileHash(file: File): Promise<string> {
  const buffer = await file.arrayBuffer();
  const digest = await crypto.subtle.digest('SHA-256', buffer);
  const bytes = new Uint8Array(digest);
  return Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('');
}

export function parseFileMetadata(fileName: string): { title: string; artist: string } {
  const ext = getExtension(fileName);
  const stem = ext ? fileName.slice(0, -ext.length) : fileName;
  const sep = stem.indexOf(' - ');
  if (sep > 0) {
    return {
      artist: stem.slice(0, sep).trim(),
      title: stem.slice(sep + 3).trim() || stem.trim(),
    };
  }
  return { title: stem.trim() || fileName, artist: '' };
}

export async function extractVideoCover(objectUrl: string): Promise<{
  coverDataUrl?: string;
  durationSeconds: number;
}> {
  return new Promise((resolve) => {
    const video = document.createElement('video');
    video.preload = 'metadata';
    video.muted = true;
    video.playsInline = true;
    video.src = objectUrl;

    let finished = false;
    const done = (result: { coverDataUrl?: string; durationSeconds: number }) => {
      if (finished) return;
      finished = true;
      video.removeAttribute('src');
      video.load();
      resolve(result);
    };

    const timer = window.setTimeout(() => done({ durationSeconds: 0 }), 5000);

    video.onerror = () => {
      window.clearTimeout(timer);
      done({ durationSeconds: 0 });
    };

    video.onloadedmetadata = () => {
      const durationMs = Number.isFinite(video.duration) ? video.duration * 1000 : 0;
      const targetSec = frameTimeMs(durationMs) / 1000;
      video.currentTime = Math.min(Math.max(0, targetSec), Math.max(0, video.duration - 0.1));
    };

    video.onseeked = () => {
      window.clearTimeout(timer);
      const durationSeconds = Number.isFinite(video.duration) ? Math.floor(video.duration) : 0;
      try {
        const vw = video.videoWidth;
        const vh = video.videoHeight;
        if (vw > 0 && vh > 0) {
          const side = Math.min(vw, vh);
          const out = Math.min(side, COVER_SIZE);
          const canvas = document.createElement('canvas');
          canvas.width = out;
          canvas.height = out;
          const ctx = canvas.getContext('2d');
          if (ctx) {
            ctx.drawImage(video, (vw - side) / 2, (vh - side) / 2, side, side, 0, 0, out, out);
            done({ coverDataUrl: canvas.toDataURL('image/jpeg', 0.85), durationSeconds });
            return;
          }
        }
      } catch {
        // Keep placeholder if canvas extraction fails.
      }
      done({ durationSeconds });
    };
  });
}

export async function probeAudioDuration(objectUrl: string): Promise<number> {
  return new Promise((resolve) => {
    const audio = document.createElement('audio');
    audio.preload = 'metadata';
    audio.src = objectUrl;
    const timer = window.setTimeout(() => resolve(0), 2500);
    audio.onloadedmetadata = () => {
      window.clearTimeout(timer);
      const seconds = Number.isFinite(audio.duration) ? Math.floor(audio.duration) : 0;
      audio.removeAttribute('src');
      audio.load();
      resolve(seconds);
    };
    audio.onerror = () => {
      window.clearTimeout(timer);
      resolve(0);
    };
  });
}

export function formatMs(ms: number): string {
  const totalSec = Math.floor(Math.max(0, ms) / 1000);
  const hours = Math.floor(totalSec / 3600);
  const minutes = Math.floor((totalSec % 3600) / 60);
  const seconds = totalSec % 60;
  if (hours >= 1) {
    return `${hours}:${String(minutes).padStart(2, '0')}:${String(seconds).padStart(2, '0')}`;
  }
  return `${minutes}:${String(seconds).padStart(2, '0')}`;
}

export function formatTimes(elapsedMs: number, totalMs: number): string {
  return `${formatMs(elapsedMs)} / ${formatMs(totalMs)}`;
}

function newest(
  entries: StateEntry[],
  getTs: (e: StateEntry) => number | undefined,
): StateEntry | undefined {
  let best: StateEntry | undefined;
  let bestTs = -Infinity;
  for (const e of entries) {
    const ts = getTs(e);
    if (ts === undefined || ts === null) continue;
    if (!best || ts > bestTs) {
      best = e;
      bestTs = ts;
    }
  }
  return best;
}

/** Exact conflict-free merge port of StateSync.LoadEffective. */
export function loadEffectiveStates(
  ownEntries: Record<string, StateEntry>,
  otherFiles: StateFile[],
): Record<string, EffectiveState> {
  const sources = [ownEntries, ...otherFiles.map((f) => f.entries ?? {})];
  const allHashes = new Set<string>();
  for (const source of sources) {
    for (const h of Object.keys(source)) allHashes.add(h);
  }

  const result: Record<string, EffectiveState> = {};
  for (const hash of allHashes) {
    const entries: StateEntry[] = [];
    for (const source of sources) {
      if (source[hash]) entries.push(source[hash]);
    }
    let playCount = 0;
    let lastPlayedMs: number | undefined;
    for (const e of entries) {
      playCount += e.plays ?? 0;
      if (typeof e.lastPlayedMs === 'number') {
        lastPlayedMs = lastPlayedMs === undefined ? e.lastPlayedMs : Math.max(lastPlayedMs, e.lastPlayedMs);
      }
    }
    result[hash] = {
      isFavorite: newest(entries, (e) => e.favAt)?.fav ?? false,
      playCount,
      lastPlayedMs,
      title: newest(entries, (e) => e.titleAt)?.title,
      artist: newest(entries, (e) => e.artistAt)?.artist,
      album: newest(entries, (e) => e.albumAt)?.album,
    };
  }
  return result;
}

export function buildStateFile(
  settings: DeviceSettings,
  ownEntries: Record<string, StateEntry>,
): StateFile {
  const sorted: Record<string, StateEntry> = {};
  for (const hash of Object.keys(ownEntries).sort()) {
    const s = ownEntries[hash];
    const empty =
      (s.plays ?? 0) === 0 &&
      s.favAt === undefined &&
      s.titleAt === undefined &&
      s.artistAt === undefined &&
      s.albumAt === undefined;
    if (!empty) sorted[hash] = s;
  }
  return {
    version: 1,
    deviceId: settings.deviceId,
    deviceName: settings.deviceName,
    entries: sorted,
  };
}

function makeDeviceId(): string {
  const bytes = new Uint8Array(16);
  crypto.getRandomValues(bytes);
  return Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('');
}

export function loadSettings(): DeviceSettings {
  try {
    const raw = localStorage.getItem(SETTINGS_KEY);
    if (raw) {
      const parsed = JSON.parse(raw) as Partial<DeviceSettings>;
      if (parsed.deviceId) {
        return {
          deviceId: parsed.deviceId,
          deviceName: parsed.deviceName || 'Web Browser',
          homePath: parsed.homePath || '~/Music/MusicLib',
          theme: parsed.theme === 'dark' ? 'dark' : 'light',
        };
      }
    }
  } catch {
    // Fallback to defaults.
  }
  const fresh: DeviceSettings = {
    deviceId: makeDeviceId(),
    deviceName: 'Web Browser',
    homePath: '~/Music/MusicLib',
    theme: 'light',
  };
  saveSettings(fresh);
  return fresh;
}

export function saveSettings(settings: DeviceSettings): void {
  try {
    localStorage.setItem(SETTINGS_KEY, JSON.stringify(settings));
  } catch {
    // Ignore storage errors.
  }
}

export function loadOwnEntries(): Record<string, StateEntry> {
  try {
    const raw = localStorage.getItem(OWN_STATE_KEY);
    return raw ? (JSON.parse(raw) as Record<string, StateEntry>) : {};
  } catch {
    return {};
  }
}

export function saveOwnEntries(entries: Record<string, StateEntry>): void {
  try {
    localStorage.setItem(OWN_STATE_KEY, JSON.stringify(entries));
  } catch {
    // Ignore storage errors.
  }
}

export function loadOtherStateFiles(): StateFile[] {
  try {
    const raw = localStorage.getItem(OTHER_STATES_KEY);
    return raw ? (JSON.parse(raw) as StateFile[]) : [];
  } catch {
    return [];
  }
}

export function saveOtherStateFiles(files: StateFile[]): void {
  try {
    localStorage.setItem(OTHER_STATES_KEY, JSON.stringify(files));
  } catch {
    // Ignore storage errors.
  }
}

export function loadTracksIndex(): Track[] {
  try {
    const raw = localStorage.getItem(TRACKS_KEY);
    return raw ? (JSON.parse(raw) as Track[]) : [];
  } catch {
    return [];
  }
}

export function saveTracksIndex(tracks: Track[]): void {
  try {
    // Strip large data URLs if storage quota is tight.
    localStorage.setItem(TRACKS_KEY, JSON.stringify(tracks));
  } catch {
    try {
      const stripped = tracks.map(({ coverDataUrl: _c, ...rest }) => rest);
      localStorage.setItem(TRACKS_KEY, JSON.stringify(stripped));
    } catch {
      // Ignore storage errors.
    }
  }
}
