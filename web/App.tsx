import { useEffect, useMemo, useRef, useState, type DragEvent, type ChangeEvent } from 'react';
import { Search, Settings, Upload, Star, X } from 'lucide-react';
import {
  buildStateFile,
  computeFileHash,
  extractVideoCover,
  isMediaFile,
  isVideoFile,
  loadEffectiveStates,
  loadOtherStateFiles,
  loadOwnEntries,
  loadSettings,
  loadTracksIndex,
  parseFileMetadata,
  probeAudioDuration,
  saveOtherStateFiles,
  saveOwnEntries,
  saveSettings,
  saveTracksIndex,
} from './core';
import type { DeviceSettings, StateEntry, StateFile, TagField, Track } from './types';
import { PlayerBar } from './components/PlayerBar';
import { SettingsDrawer } from './components/SettingsDrawer';

export default function App() {
  const [settings, setSettings] = useState<DeviceSettings>(() => loadSettings());
  const [tracks, setTracks] = useState<Track[]>(() => loadTracksIndex());
  const [ownEntries, setOwnEntries] = useState<Record<string, StateEntry>>(() => loadOwnEntries());
  const [otherDevices, setOtherDevices] = useState<StateFile[]>(() => loadOtherStateFiles());
  const [searchQuery, setSearchQuery] = useState('');
  const [selectedHash, setSelectedHash] = useState<string | null>(null);
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [status, setStatus] = useState('Ready');
  const [isDragging, setIsDragging] = useState(false);

  // Playback state
  const mediaRef = useRef<HTMLAudioElement | null>(null);
  const objectUrlsRef = useRef<Map<string, string>>(new Map());
  const [isPlaying, setIsPlaying] = useState(false);
  const [currentTimeMs, setCurrentTimeMs] = useState(0);
  const [durationMs, setDurationMs] = useState(0);
  const [volume, setVolume] = useState(100);
  const playRegisteredForRef = useRef<string | null>(null);
  const [, setObjectUrlRevision] = useState(0);

  // Tag override modal
  const [editingHash, setEditingHash] = useState<string | null>(null);
  const [draftTitle, setDraftTitle] = useState('');
  const [draftArtist, setDraftArtist] = useState('');
  const [draftAlbum, setDraftAlbum] = useState('');

  const mediaInputRef = useRef<HTMLInputElement | null>(null);
  const stateInputRef = useRef<HTMLInputElement | null>(null);

  // Sync theme class on document root
  useEffect(() => {
    document.documentElement.classList.toggle('dark', settings.theme === 'dark');
    saveSettings(settings);
  }, [settings]);

  useEffect(() => {
    saveOwnEntries(ownEntries);
  }, [ownEntries]);

  useEffect(() => {
    saveOtherStateFiles(otherDevices);
  }, [otherDevices]);

  useEffect(() => {
    saveTracksIndex(tracks);
  }, [tracks]);

  // Revoke object URLs on unmount
  useEffect(() => {
    const urls = objectUrlsRef.current;
    return () => {
      for (const url of urls.values()) URL.revokeObjectURL(url);
      urls.clear();
    };
  }, []);

  const effectiveMap = useMemo(
    () => loadEffectiveStates(ownEntries, otherDevices),
    [ownEntries, otherDevices],
  );

  const displayTracks = useMemo(() => {
    const q = searchQuery.trim().toLowerCase();
    return tracks
      .map((track) => {
        const state = effectiveMap[track.hash];
        const title = state?.title?.trim() ? state.title : track.title;
        const artist = state?.artist?.trim() ? state.artist : track.artist;
        const album = state?.album?.trim() ? state.album : track.album;
        return {
          track,
          title,
          artist,
          album,
          isFavorite: state?.isFavorite ?? false,
          playCount: state?.playCount ?? 0,
        };
      })
      .filter((item) => {
        if (!q) return true;
        return item.title.toLowerCase().includes(q) || item.artist.toLowerCase().includes(q);
      })
      .sort((a, b) => a.title.localeCompare(b.title, undefined, { sensitivity: 'base' }));
  }, [tracks, effectiveMap, searchQuery]);

  const selectedItem = useMemo(
    () => displayTracks.find((d) => d.track.hash === selectedHash) ??
      (() => {
        const t = tracks.find((tr) => tr.hash === selectedHash);
        if (!t) return null;
        const s = effectiveMap[t.hash];
        return {
          track: t,
          title: s?.title?.trim() ? s.title : t.title,
          artist: s?.artist?.trim() ? s.artist : t.artist,
          album: s?.album?.trim() ? s.album : t.album,
          isFavorite: s?.isFavorite ?? false,
          playCount: s?.playCount ?? 0,
        };
      })(),
    [displayTracks, tracks, selectedHash, effectiveMap],
  );

  const registerPlay = (hash: string) => {
    setOwnEntries((prev) => {
      const existing = prev[hash] ?? { plays: 0 };
      return {
        ...prev,
        [hash]: {
          ...existing,
          plays: (existing.plays ?? 0) + 1,
          lastPlayedMs: Date.now(),
        },
      };
    });
  };

  const toggleFavorite = (hash: string) => {
    const current = effectiveMap[hash]?.isFavorite ?? false;
    setOwnEntries((prev) => {
      const existing = prev[hash] ?? { plays: 0 };
      return {
        ...prev,
        [hash]: {
          ...existing,
          fav: !current,
          favAt: Date.now(),
        },
      };
    });
  };

  const applyOverride = (hash: string, field: TagField, value: string) => {
    const trimmed = value.trim();
    const cleaned = trimmed.length > 0 ? trimmed : null;
    const now = Date.now();
    setOwnEntries((prev) => {
      const existing = prev[hash] ?? { plays: 0 };
      if (field === 'title') return { ...prev, [hash]: { ...existing, title: cleaned, titleAt: now } };
      if (field === 'artist') return { ...prev, [hash]: { ...existing, artist: cleaned, artistAt: now } };
      return { ...prev, [hash]: { ...existing, album: cleaned, albumAt: now } };
    });
  };

  const handleSelectTrack = (hash: string) => {
    setSelectedHash(hash);
    playRegisteredForRef.current = null;
    setCurrentTimeMs(0);
    const url = objectUrlsRef.current.get(hash);
    const el = mediaRef.current;
    if (!el) return;
    if (!url) {
      el.pause();
      el.removeAttribute('src');
      el.load();
      setIsPlaying(false);
      const t = tracks.find((tr) => tr.hash === hash);
      setDurationMs((t?.durationSeconds ?? 0) * 1000);
      return;
    }
    el.src = url;
    el.volume = volume / 100;
    void el.play().catch(() => {
      setIsPlaying(false);
    });
  };

  const handlePlayPause = () => {
    const el = mediaRef.current;
    if (!el || !selectedHash || !objectUrlsRef.current.has(selectedHash)) return;
    if (el.paused) {
      if (!el.src) el.src = objectUrlsRef.current.get(selectedHash)!;
      void el.play().catch(() => setIsPlaying(false));
    } else {
      el.pause();
    }
  };

  const handleSeek = (fraction: number) => {
    const el = mediaRef.current;
    if (!el || !Number.isFinite(el.duration) || el.duration <= 0) return;
    const targetSec = Math.min(Math.max(0, fraction), 1) * el.duration;
    el.currentTime = targetSec;
    setCurrentTimeMs(targetSec * 1000);
  };

  const handleVolumeChange = (next: number) => {
    setVolume(next);
    if (mediaRef.current) mediaRef.current.volume = next / 100;
  };

  const importFiles = async (fileList: FileList | File[]) => {
    const files = Array.from(fileList);
    if (files.length === 0) return;
    setStatus(`Importing ${files.length} file(s)...`);

    let added = 0;
    let duplicates = 0;
    let skipped = 0;
    const newTracks: Track[] = [];
    const updatedTracks = new Map<string, Partial<Track>>();

    const existingByHash = new Map(tracks.map((t) => [t.hash, t]));

    for (const file of files) {
      if (!isMediaFile(file.name)) {
        skipped++;
        continue;
      }
      try {
        const hash = await computeFileHash(file);
        const existingUrl = objectUrlsRef.current.get(hash);
        const objectUrl = existingUrl ?? URL.createObjectURL(file);
        objectUrlsRef.current.set(hash, objectUrl);

        if (existingByHash.has(hash)) {
          duplicates++;
          // Refresh missing cover/duration if re-imported into a new session
          const existing = existingByHash.get(hash)!;
          if (!existing.coverDataUrl && existing.isVideo) {
            const info = await extractVideoCover(objectUrl);
            updatedTracks.set(hash, {
              coverDataUrl: info.coverDataUrl,
              durationSeconds: existing.durationSeconds || info.durationSeconds,
            });
          }
          continue;
        }

        const isVideo = isVideoFile(file.name);
        const meta = parseFileMetadata(file.name);
        let durationSeconds = 0;
        let coverDataUrl: string | undefined;

        if (isVideo) {
          const info = await extractVideoCover(objectUrl);
          durationSeconds = info.durationSeconds;
          coverDataUrl = info.coverDataUrl;
        } else {
          durationSeconds = await probeAudioDuration(objectUrl);
        }

        const track: Track = {
          hash,
          fileName: file.name,
          relPath: file.name,
          sizeBytes: file.size,
          title: meta.title,
          artist: meta.artist,
          album: '',
          durationSeconds,
          isVideo,
          dateAddedIso: new Date().toISOString(),
          coverDataUrl,
        };
        existingByHash.set(hash, track);
        newTracks.push(track);
        added++;
      } catch {
        skipped++;
      }
    }

    if (newTracks.length > 0 || updatedTracks.size > 0) {
      setTracks((prev) => {
        const merged = prev.map((t) => (updatedTracks.has(t.hash) ? { ...t, ...updatedTracks.get(t.hash) } : t));
        return [...merged, ...newTracks];
      });
    }
    setObjectUrlRevision((r) => r + 1);
    setStatus(`Imported ${added}, already had ${duplicates}, skipped ${skipped}.`);
  };

  const handleMediaInputChange = (e: ChangeEvent<HTMLInputElement>) => {
    if (e.target.files) void importFiles(e.target.files);
    e.target.value = '';
  };

  const handleExportState = () => {
    const file = buildStateFile(settings, ownEntries);
    const json = JSON.stringify(file, null, 2);
    const blob = new Blob([json], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `state-${settings.deviceId}.json`;
    a.click();
    URL.revokeObjectURL(url);
    setStatus(`Exported state-${settings.deviceId.slice(0, 8)}.json`);
  };

  const handleImportStateChange = async (e: ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    e.target.value = '';
    if (!file) return;
    try {
      const parsed = JSON.parse(await file.text()) as StateFile;
      if (!parsed.deviceId || typeof parsed.entries !== 'object') {
        setStatus('Invalid state file format.');
        return;
      }
      if (parsed.deviceId === settings.deviceId) {
        setStatus('Ignored: that state file belongs to this device.');
        return;
      }
      setOtherDevices((prev) => [
        ...prev.filter((d) => d.deviceId !== parsed.deviceId),
        parsed,
      ]);
      setStatus(`Merged state from ${parsed.deviceName || parsed.deviceId.slice(0, 8)}.`);
    } catch {
      setStatus('Could not read state JSON file.');
    }
  };

  const openTagEditor = (hash: string) => {
    const track = tracks.find((t) => t.hash === hash);
    if (!track) return;
    const state = effectiveMap[hash];
    setDraftTitle(state?.title ?? track.title);
    setDraftArtist(state?.artist ?? track.artist);
    setDraftAlbum(state?.album ?? track.album);
    setEditingHash(hash);
  };

  const saveTagOverrides = () => {
    if (!editingHash) return;
    const track = tracks.find((t) => t.hash === editingHash);
    if (track) {
      if (draftTitle.trim() !== track.title) applyOverride(editingHash, 'title', draftTitle);
      else if (effectiveMap[editingHash]?.title) applyOverride(editingHash, 'title', '');
      if (draftArtist.trim() !== track.artist) applyOverride(editingHash, 'artist', draftArtist);
      else if (effectiveMap[editingHash]?.artist) applyOverride(editingHash, 'artist', '');
      if (draftAlbum.trim() !== track.album) applyOverride(editingHash, 'album', draftAlbum);
      else if (effectiveMap[editingHash]?.album) applyOverride(editingHash, 'album', '');
      setStatus('Saved tag overrides (synced via state JSON).');
    }
    setEditingHash(null);
  };

  const handleDrop = (e: DragEvent<HTMLDivElement>) => {
    e.preventDefault();
    setIsDragging(false);
    if (e.dataTransfer.files?.length) void importFiles(e.dataTransfer.files);
  };

  return (
    <div
      className="relative flex h-full flex-col gap-3 overflow-hidden"
      style={{ backgroundColor: 'var(--ml-bg)', color: 'var(--ml-text)' }}
      onDragOver={(e) => {
        e.preventDefault();
        if (!isDragging) setIsDragging(true);
      }}
      onDragLeave={(e) => {
        if (e.currentTarget.contains(e.relatedTarget as Node)) return;
        setIsDragging(false);
      }}
      onDrop={handleDrop}
    >
      {/* Hidden audio engine */}
      <audio
        ref={mediaRef}
        preload="metadata"
        onPlay={() => {
          setIsPlaying(true);
          if (selectedHash && playRegisteredForRef.current !== selectedHash) {
            playRegisteredForRef.current = selectedHash;
            registerPlay(selectedHash);
          }
        }}
        onPause={() => setIsPlaying(false)}
        onEnded={() => setIsPlaying(false)}
        onTimeUpdate={(e) => {
          setCurrentTimeMs(e.currentTarget.currentTime * 1000);
        }}
        onLoadedMetadata={(e) => {
          if (Number.isFinite(e.currentTarget.duration)) {
            setDurationMs(e.currentTarget.duration * 1000);
          }
        }}
      />

      {/* Hidden pickers */}
      <input
        ref={mediaInputRef}
        type="file"
        multiple
        accept=".mp3,.flac,.m4a,.ogg,.opus,.wav,.aac,.wma,.mp4,.mkv,.webm,.mov,.avi,audio/*,video/*"
        className="hidden"
        onChange={handleMediaInputChange}
      />
      <input
        ref={stateInputRef}
        type="file"
        accept=".json,application/json"
        className="hidden"
        onChange={handleImportStateChange}
      />

      {/* Top row: floating search card (2/5 width on desktop) + empty slot for floating gear */}
      <header className="grid shrink-0 grid-cols-[1fr_44px] items-center gap-3 px-4 pt-4 sm:grid-cols-[2fr_3fr_44px]">
        <div
          className="flex h-[44px] items-center gap-2.5 rounded-[10px] border px-4"
          style={{
            backgroundColor: 'var(--ml-surface)',
            borderColor: 'var(--ml-border)',
            boxShadow: 'var(--ml-shadow)',
          }}
        >
          <Search className="h-3.5 w-3.5 shrink-0 opacity-60" />
          <input
            type="text"
            placeholder="Search"
            value={searchQuery}
            onChange={(e) => setSearchQuery(e.target.value)}
            className="w-full bg-transparent text-sm outline-none placeholder:opacity-55"
            style={{ color: 'var(--ml-text)' }}
          />
          {searchQuery && (
            <button
              type="button"
              onClick={() => setSearchQuery('')}
              aria-label="Clear search"
              className="cursor-pointer opacity-50 hover:opacity-80"
            >
              <X className="h-3.5 w-3.5" />
            </button>
          )}
        </div>
        <div className="hidden sm:block" />
        <div className="h-[44px] w-[44px]" />
      </header>

      {/* Middle: plain-text track list directly on the grey backdrop */}
      <main className="min-h-0 flex-1 overflow-y-auto px-4">
        {displayTracks.length === 0 ? (
          <div className="flex h-full flex-col items-center justify-center gap-3 text-center">
            <p className="text-sm" style={{ color: 'var(--ml-text-muted)' }}>
              {tracks.length === 0
                ? 'Your library is empty. Drop audio or video files here, or import them to start playing.'
                : 'No tracks match your search.'}
            </p>
            {tracks.length === 0 && (
              <div className="flex flex-wrap items-center justify-center gap-2">
                <button
                  type="button"
                  onClick={() => mediaInputRef.current?.click()}
                  className="flex cursor-pointer items-center gap-1.5 rounded-lg px-4 py-2 text-sm font-medium text-white transition-opacity hover:opacity-90"
                  style={{ backgroundColor: '#00796B' }}
                >
                  <Upload className="h-4 w-4" />
                  Import media
                </button>
                <button
                  type="button"
                  onClick={() => setSettingsOpen(true)}
                  className="cursor-pointer rounded-lg border px-4 py-2 text-sm transition-colors hover:bg-black/5 dark:hover:bg-white/10"
                  style={{
                    backgroundColor: 'var(--ml-surface)',
                    borderColor: 'var(--ml-border)',
                    color: 'var(--ml-text)',
                  }}
                >
                  Install &amp; Apple Guide
                </button>
              </div>
            )}
          </div>
        ) : (
          <ul className="space-y-0.5 pb-2">
            {displayTracks.map((item) => {
              const selected = item.track.hash === selectedHash;
              return (
                <li key={item.track.hash}>
                  <button
                    type="button"
                    onClick={() => handleSelectTrack(item.track.hash)}
                    className="group flex w-full cursor-pointer items-center gap-3 px-3 py-1.5 text-left transition-colors"
                    style={{
                      color: selected ? 'var(--ml-track-selected)' : 'var(--ml-text)',
                    }}
                  >
                    {/* 44x44 square cover matching LibraryPage.xaml */}
                    <div
                      className="flex h-[44px] w-[44px] shrink-0 items-center justify-center overflow-hidden rounded-[6px]"
                      style={{ backgroundColor: 'var(--ml-cover-bg)' }}
                    >
                      {item.track.coverDataUrl ? (
                        <img
                          src={item.track.coverDataUrl}
                          alt=""
                          className="h-full w-full object-cover"
                        />
                      ) : (
                        <span className="select-none text-[20px] opacity-60" aria-hidden="true">
                          &#9834;
                        </span>
                      )}
                    </div>
                    <div className="min-w-0 flex-1">
                      <div
                        className={`truncate text-sm transition-colors ${
                          selected
                            ? ''
                            : 'group-hover:text-[#00897B] dark:group-hover:text-[#80CBC4]'
                        }`}
                      >
                        {item.title}
                      </div>
                      <div className="truncate text-[11px] opacity-70">
                        {item.artist || item.track.fileName}
                      </div>
                    </div>
                    <div className="flex shrink-0 items-center gap-2 text-[11px] opacity-60">
                      {item.isFavorite && (
                        <Star className="h-3.5 w-3.5 text-[#00796B] dark:text-[#4DB6AC]" fill="currentColor" />
                      )}
                      {item.playCount > 0 && <span>{item.playCount}x</span>}
                    </div>
                  </button>
                </li>
              );
            })}
          </ul>
        )}
      </main>

      {/* Bottom: floating player card */}
      <footer className="shrink-0 px-4 pb-4">
        <div
          className="rounded-[16px] border p-[14px]"
          style={{
            backgroundColor: 'var(--ml-surface)',
            borderColor: 'var(--ml-border)',
            boxShadow: 'var(--ml-shadow)',
          }}
        >
          <PlayerBar
            title={selectedItem?.title ?? ''}
            artist={selectedItem?.artist ?? ''}
            coverUrl={selectedItem?.track.coverDataUrl}
            hasTrack={Boolean(selectedItem)}
            hasAudioSource={Boolean(selectedHash && objectUrlsRef.current.has(selectedHash))}
            isPlaying={isPlaying}
            isFavorite={selectedItem?.isFavorite ?? false}
            playCount={selectedItem?.playCount ?? 0}
            currentTimeMs={currentTimeMs}
            durationMs={durationMs}
            volume={volume}
            onPlayPause={handlePlayPause}
            onSeek={handleSeek}
            onVolumeChange={handleVolumeChange}
            onToggleFavorite={() => selectedHash && toggleFavorite(selectedHash)}
            onEditTags={() => selectedHash && openTagEditor(selectedHash)}
          />
        </div>
      </footer>

      {/* Slide-in Settings view from the right */}
      <SettingsDrawer
        open={settingsOpen}
        settings={settings}
        status={status}
        trackCount={tracks.length}
        otherDevices={otherDevices}
        onChangeHomePath={(homePath) => setSettings((s) => ({ ...s, homePath }))}
        onChangeDeviceName={(deviceName) => setSettings((s) => ({ ...s, deviceName }))}
        onToggleTheme={() => setSettings((s) => ({ ...s, theme: s.theme === 'dark' ? 'light' : 'dark' }))}
        onImportMedia={() => mediaInputRef.current?.click()}
        onExportState={handleExportState}
        onImportStateFile={() => stateInputRef.current?.click()}
        onClearLibrary={() => {
          mediaRef.current?.pause();
          setIsPlaying(false);
          setSelectedHash(null);
          setTracks([]);
          setStatus('Cleared local track index (device state retained).');
        }}
      />

      {/* Floating gear button — always on top, turns red #D13438 while Settings is open */}
      <button
        type="button"
        onClick={() => setSettingsOpen((o) => !o)}
        aria-label="Settings"
        title="Settings"
        className="fixed top-4 right-4 z-30 flex h-[44px] w-[44px] cursor-pointer items-center justify-center rounded-[10px] border transition-colors"
        style={{
          backgroundColor: settingsOpen ? 'var(--ml-gear-red)' : 'var(--ml-surface)',
          borderColor: settingsOpen ? 'var(--ml-gear-red)' : 'var(--ml-border)',
          color: settingsOpen ? '#FFFFFF' : 'var(--ml-text)',
          boxShadow: 'var(--ml-shadow)',
        }}
      >
        <Settings className="h-4 w-4" />
      </button>

      {/* Drag-and-drop overlay */}
      {isDragging && (
        <div className="pointer-events-none fixed inset-0 z-40 flex items-center justify-center bg-black/25 backdrop-blur-[1px]">
          <div
            className="rounded-xl border px-6 py-4 text-sm font-medium"
            style={{
              backgroundColor: 'var(--ml-surface)',
              borderColor: '#00796B',
              boxShadow: 'var(--ml-shadow)',
            }}
          >
            Drop audio or video files to import into MusicLib
          </div>
        </div>
      )}

      {/* Tag override dialog */}
      {editingHash && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/35 p-4">
          <div
            className="w-full max-w-sm rounded-xl border p-4"
            style={{
              backgroundColor: 'var(--ml-surface)',
              borderColor: 'var(--ml-border)',
              boxShadow: 'var(--ml-shadow)',
            }}
          >
            <div className="mb-3 flex items-center justify-between">
              <h2 className="text-sm font-medium">Edit tag overrides</h2>
              <button
                type="button"
                onClick={() => setEditingHash(null)}
                className="cursor-pointer opacity-60 hover:opacity-100"
                aria-label="Close"
              >
                <X className="h-4 w-4" />
              </button>
            </div>
            <div className="flex flex-col gap-2.5">
              <label className="flex flex-col gap-1 text-xs">
                <span style={{ color: 'var(--ml-text-muted)' }}>Title</span>
                <input
                  type="text"
                  value={draftTitle}
                  onChange={(e) => setDraftTitle(e.target.value)}
                  className="rounded-lg border bg-transparent px-3 py-1.5 text-sm outline-none focus:border-[#00796B]"
                  style={{ borderColor: 'var(--ml-border)' }}
                />
              </label>
              <label className="flex flex-col gap-1 text-xs">
                <span style={{ color: 'var(--ml-text-muted)' }}>Artist</span>
                <input
                  type="text"
                  value={draftArtist}
                  onChange={(e) => setDraftArtist(e.target.value)}
                  className="rounded-lg border bg-transparent px-3 py-1.5 text-sm outline-none focus:border-[#00796B]"
                  style={{ borderColor: 'var(--ml-border)' }}
                />
              </label>
              <label className="flex flex-col gap-1 text-xs">
                <span style={{ color: 'var(--ml-text-muted)' }}>Album</span>
                <input
                  type="text"
                  value={draftAlbum}
                  onChange={(e) => setDraftAlbum(e.target.value)}
                  className="rounded-lg border bg-transparent px-3 py-1.5 text-sm outline-none focus:border-[#00796B]"
                  style={{ borderColor: 'var(--ml-border)' }}
                />
              </label>
              <div className="mt-2 flex justify-end gap-2">
                <button
                  type="button"
                  onClick={() => setEditingHash(null)}
                  className="cursor-pointer rounded-lg border px-3 py-1.5 text-xs"
                  style={{ borderColor: 'var(--ml-border)' }}
                >
                  Cancel
                </button>
                <button
                  type="button"
                  onClick={saveTagOverrides}
                  className="cursor-pointer rounded-lg px-3 py-1.5 text-xs font-medium text-white"
                  style={{ backgroundColor: '#00796B' }}
                >
                  Save
                </button>
              </div>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
