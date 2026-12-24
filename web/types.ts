export type TagField = 'title' | 'artist' | 'album';

export interface Track {
  hash: string;
  fileName: string;
  relPath: string;
  sizeBytes: number;
  title: string;
  artist: string;
  album: string;
  durationSeconds: number;
  isVideo: boolean;
  dateAddedIso: string;
  coverDataUrl?: string;
}

export interface StateEntry {
  plays: number;
  lastPlayedMs?: number;
  fav?: boolean;
  favAt?: number;
  title?: string | null;
  titleAt?: number;
  artist?: string | null;
  artistAt?: number;
  album?: string | null;
  albumAt?: number;
}

export interface StateFile {
  version: number;
  deviceId: string;
  deviceName: string;
  entries: Record<string, StateEntry>;
}

export interface EffectiveState {
  isFavorite: boolean;
  playCount: number;
  lastPlayedMs?: number;
  title?: string | null;
  artist?: string | null;
  album?: string | null;
}

export interface DeviceSettings {
  deviceId: string;
  deviceName: string;
  homePath: string;
  theme: 'light' | 'dark';
}
