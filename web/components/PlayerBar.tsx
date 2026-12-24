import type { WheelEvent } from 'react';
import { Volume2, VolumeX, Play, Pause, Star, Pencil } from 'lucide-react';
import { formatTimes } from '../core';

interface PlayerBarProps {
  title: string;
  artist: string;
  coverUrl?: string;
  hasTrack: boolean;
  hasAudioSource: boolean;
  isPlaying: boolean;
  isFavorite: boolean;
  playCount: number;
  currentTimeMs: number;
  durationMs: number;
  volume: number;
  onPlayPause: () => void;
  onSeek: (fraction: number) => void;
  onVolumeChange: (volume: number) => void;
  onToggleFavorite: () => void;
  onEditTags: () => void;
}

const WHEEL_VOLUME_STEP = 5;

export function PlayerBar({
  title,
  artist,
  coverUrl,
  hasTrack,
  hasAudioSource,
  isPlaying,
  isFavorite,
  playCount,
  currentTimeMs,
  durationMs,
  volume,
  onPlayPause,
  onSeek,
  onVolumeChange,
  onToggleFavorite,
  onEditTags,
}: PlayerBarProps) {
  const seekValue = durationMs > 0 ? Math.min(1000, Math.round((currentTimeMs / durationMs) * 1000)) : 0;

  const handleVolumeWheel = (e: WheelEvent<HTMLInputElement>) => {
    e.preventDefault();
    const delta = e.deltaY < 0 ? WHEEL_VOLUME_STEP : -WHEEL_VOLUME_STEP;
    onVolumeChange(Math.min(100, Math.max(0, volume + delta)));
  };

  return (
    <div className="flex items-start gap-3">
      {/* 88x88 cover square matching PlayerPanel.xaml */}
      <div
        className="relative flex h-[88px] w-[88px] shrink-0 items-center justify-center overflow-hidden rounded-[10px]"
        style={{ backgroundColor: 'var(--ml-cover-bg)' }}
      >
        {coverUrl ? (
          <img src={coverUrl} alt={title} className="h-full w-full object-cover" />
        ) : (
          <span className="select-none text-[32px] opacity-60" aria-hidden="true">
            &#9834;
          </span>
        )}
      </div>

      <div className="flex min-w-0 flex-1 flex-col gap-2">
        {/* Top row: artist + title | actions | volume */}
        <div className="flex items-center gap-2">
          <div className="min-w-0 flex-1">
            <div className="truncate text-[12px]" style={{ color: 'var(--ml-text-muted)' }}>
              {artist || (hasTrack ? 'Unknown artist' : '')}
            </div>
            <div className="flex items-center gap-2">
              <span className="truncate text-[16px] leading-snug font-normal">
                {hasTrack ? title : 'Nothing selected'}
              </span>
              {hasTrack && (
                <div className="flex shrink-0 items-center gap-1">
                  <button
                    type="button"
                    onClick={onToggleFavorite}
                    title={isFavorite ? 'Remove favorite' : 'Mark favorite'}
                    className="cursor-pointer rounded p-1 transition-colors hover:bg-black/5 dark:hover:bg-white/10"
                    style={{ color: isFavorite ? 'var(--ml-track-selected)' : 'var(--ml-text-muted)' }}
                  >
                    <Star className="h-3.5 w-3.5" fill={isFavorite ? 'currentColor' : 'none'} />
                  </button>
                  <button
                    type="button"
                    onClick={onEditTags}
                    title="Edit tag overrides"
                    className="cursor-pointer rounded p-1 transition-colors hover:bg-black/5 dark:hover:bg-white/10"
                    style={{ color: 'var(--ml-text-muted)' }}
                  >
                    <Pencil className="h-3.5 w-3.5" />
                  </button>
                  {playCount > 0 && (
                    <span className="text-[11px]" style={{ color: 'var(--ml-text-muted)' }}>
                      {playCount}x
                    </span>
                  )}
                </div>
              )}
            </div>
          </div>

          <button
            type="button"
            onClick={() => onVolumeChange(volume > 0 ? 0 : 100)}
            title={volume > 0 ? 'Mute' : 'Unmute'}
            className="hidden cursor-pointer items-center justify-center rounded p-1 sm:flex"
            style={{ color: 'var(--ml-text-muted)' }}
          >
            {volume === 0 ? <VolumeX className="h-4 w-4" /> : <Volume2 className="h-4 w-4" />}
          </button>
          <input
            type="range"
            min={0}
            max={100}
            step={1}
            value={volume}
            onChange={(e) => onVolumeChange(Number(e.target.value))}
            onWheel={handleVolumeWheel}
            aria-label="Volume"
            className="hidden w-[120px] cursor-pointer accent-[#00796B] sm:block"
          />
        </div>

        {/* Bottom row: play/pause | seekbar | time */}
        <div className="flex items-center gap-3 pt-1">
          <button
            type="button"
            onClick={onPlayPause}
            disabled={!hasTrack || !hasAudioSource}
            aria-label={isPlaying ? 'Pause' : 'Play'}
            className="flex h-8 w-9 shrink-0 cursor-pointer items-center justify-center rounded-md border text-sm transition-opacity disabled:cursor-not-allowed disabled:opacity-40"
            style={{
              borderColor: 'var(--ml-border)',
              backgroundColor: 'rgba(128,128,128,0.1)',
              color: 'var(--ml-text)',
            }}
          >
            {isPlaying ? <Pause className="h-3.5 w-3.5" fill="currentColor" /> : <Play className="h-3.5 w-3.5" fill="currentColor" />}
          </button>

          <input
            type="range"
            min={0}
            max={1000}
            step={1}
            value={seekValue}
            disabled={!hasTrack || !hasAudioSource || durationMs <= 0}
            onChange={(e) => onSeek(Number(e.target.value) / 1000)}
            aria-label="Seek"
            className="flex-1 cursor-pointer accent-[#00796B] disabled:cursor-not-allowed disabled:opacity-40"
          />

          <span
            className="shrink-0 text-[12px] tabular-nums"
            style={{ color: 'var(--ml-text-muted)' }}
          >
            {formatTimes(currentTimeMs, durationMs)}
          </span>
        </div>

        {hasTrack && !hasAudioSource && (
          <div className="text-[11px]" style={{ color: 'var(--ml-text-muted)' }}>
            Re-import this file to play it in this session (metadata and play state are preserved).
          </div>
        )}
      </div>
    </div>
  );
}
