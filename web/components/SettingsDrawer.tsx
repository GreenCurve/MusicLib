import { Upload, Download, Sun, Moon, FolderSync, Monitor, Smartphone, Laptop, Terminal, Package } from 'lucide-react';
import type { DeviceSettings, StateFile } from '../types';

interface SettingsDrawerProps {
  open: boolean;
  settings: DeviceSettings;
  status: string;
  trackCount: number;
  otherDevices: StateFile[];
  onChangeHomePath: (path: string) => void;
  onChangeDeviceName: (name: string) => void;
  onToggleTheme: () => void;
  onImportMedia: () => void;
  onExportState: () => void;
  onImportStateFile: () => void;
  onClearLibrary: () => void;
}

export function SettingsDrawer({
  open,
  settings,
  status,
  trackCount,
  otherDevices,
  onChangeHomePath,
  onChangeDeviceName,
  onToggleTheme,
  onImportMedia,
  onExportState,
  onImportStateFile,
  onClearLibrary,
}: SettingsDrawerProps) {
  return (
    <div
      className="fixed inset-0 z-20 overflow-y-auto p-4 transition-transform duration-[220ms]"
      style={{
        backgroundColor: 'var(--ml-bg)',
        transform: open ? 'translateX(0)' : 'translateX(100%)',
        transitionTimingFunction: open ? 'cubic-bezier(0.16, 1, 0.3, 1)' : 'cubic-bezier(0.7, 0, 0.84, 0)',
        pointerEvents: open ? 'auto' : 'none',
      }}
      aria-hidden={!open}
    >
      <div className="mx-auto flex max-w-2xl flex-col gap-5">
        {/* Same height as gear button (44px) so title lines up */}
        <div className="mr-14 flex h-[44px] items-center justify-between">
          <h1 className="text-[20px] font-normal">Settings</h1>
          <button
            type="button"
            onClick={onToggleTheme}
            className="flex cursor-pointer items-center gap-2 rounded-lg border px-3 py-1.5 text-xs transition-colors hover:bg-black/5 dark:hover:bg-white/10"
            style={{
              backgroundColor: 'var(--ml-surface)',
              borderColor: 'var(--ml-border)',
              color: 'var(--ml-text)',
            }}
          >
            {settings.theme === 'dark' ? <Sun className="h-3.5 w-3.5" /> : <Moon className="h-3.5 w-3.5" />}
            <span>{settings.theme === 'dark' ? 'Light theme' : 'Dark theme'}</span>
          </button>
        </div>

        {/* Library & device configuration */}
        <section
          className="flex flex-col gap-3 rounded-xl border p-4"
          style={{
            backgroundColor: 'var(--ml-surface)',
            borderColor: 'var(--ml-border)',
            boxShadow: 'var(--ml-shadow)',
          }}
        >
          <label className="flex flex-col gap-1">
            <span className="text-xs font-medium" style={{ color: 'var(--ml-text-muted)' }}>
              Library home (Syncthing folder)
            </span>
            <input
              type="text"
              value={settings.homePath}
              onChange={(e) => onChangeHomePath(e.target.value)}
              className="rounded-lg border bg-transparent px-3 py-2 text-sm outline-none focus:border-[#00796B]"
              style={{ borderColor: 'var(--ml-border)', color: 'var(--ml-text)' }}
            />
          </label>

          <label className="flex flex-col gap-1">
            <span className="text-xs font-medium" style={{ color: 'var(--ml-text-muted)' }}>
              Device name
            </span>
            <input
              type="text"
              value={settings.deviceName}
              onChange={(e) => onChangeDeviceName(e.target.value)}
              className="rounded-lg border bg-transparent px-3 py-2 text-sm outline-none focus:border-[#00796B]"
              style={{ borderColor: 'var(--ml-border)', color: 'var(--ml-text)' }}
            />
          </label>

          <div className="flex flex-wrap items-center gap-2 pt-1">
            <button
              type="button"
              onClick={onImportMedia}
              className="flex cursor-pointer items-center gap-1.5 rounded-lg border px-3 py-1.5 text-sm font-medium text-white transition-opacity hover:opacity-90"
              style={{ backgroundColor: '#00796B', borderColor: '#00796B' }}
            >
              <Upload className="h-3.5 w-3.5" />
              Import...
            </button>
            <button
              type="button"
              onClick={onExportState}
              className="flex cursor-pointer items-center gap-1.5 rounded-lg border px-3 py-1.5 text-sm transition-colors hover:bg-black/5 dark:hover:bg-white/10"
              style={{ borderColor: 'var(--ml-border)', color: 'var(--ml-text)' }}
            >
              <Download className="h-3.5 w-3.5" />
              Export state JSON
            </button>
            <button
              type="button"
              onClick={onImportStateFile}
              className="flex cursor-pointer items-center gap-1.5 rounded-lg border px-3 py-1.5 text-sm transition-colors hover:bg-black/5 dark:hover:bg-white/10"
              style={{ borderColor: 'var(--ml-border)', color: 'var(--ml-text)' }}
            >
              <FolderSync className="h-3.5 w-3.5" />
              Merge device state...
            </button>
            {trackCount > 0 && (
              <button
                type="button"
                onClick={onClearLibrary}
                className="ml-auto cursor-pointer rounded-lg border px-3 py-1.5 text-xs transition-colors hover:bg-black/5 dark:hover:bg-white/10"
                style={{ borderColor: 'var(--ml-border)', color: 'var(--ml-text-muted)' }}
              >
                Clear index
              </button>
            )}
          </div>

          <div className="flex flex-wrap items-center justify-between gap-2 border-t pt-2.5 text-xs" style={{ borderColor: 'var(--ml-border)', color: 'var(--ml-text-muted)' }}>
            <span>
              Device: {settings.deviceName} ({settings.deviceId.slice(0, 8)})
            </span>
            <span>{status}</span>
          </div>

          {otherDevices.length > 0 && (
            <div className="border-t pt-2.5 text-xs" style={{ borderColor: 'var(--ml-border)', color: 'var(--ml-text-muted)' }}>
              <div className="mb-1 font-medium">Merged devices ({otherDevices.length}):</div>
              <ul className="space-y-0.5">
                {otherDevices.map((d) => (
                  <li key={d.deviceId}>
                    {d.deviceName} ({d.deviceId.slice(0, 8)}) — {Object.keys(d.entries ?? {}).length} entries
                  </li>
                ))}
              </ul>
            </div>
          )}
        </section>

        {/* Distribution & macOS / iOS compatibility summary */}
        <section
          className="flex flex-col gap-3 rounded-xl border p-4"
          style={{
            backgroundColor: 'var(--ml-surface)',
            borderColor: 'var(--ml-border)',
            boxShadow: 'var(--ml-shadow)',
          }}
        >
          <div className="flex items-center gap-2 text-sm font-medium">
            <Package className="h-4 w-4 text-[#00796B]" />
            <span>Distribution &amp; Platform Status</span>
          </div>

          <div className="grid gap-2.5 text-xs sm:grid-cols-2">
            <div className="rounded-lg border p-3" style={{ borderColor: 'var(--ml-border)' }}>
              <div className="mb-1 flex items-center gap-1.5 font-medium">
                <Monitor className="h-3.5 w-3.5 text-[#00796B]" />
                Windows Desktop (.exe)
              </div>
              <p style={{ color: 'var(--ml-text-muted)' }}>
                Inno Setup script added at <code>installer/MusicLib.iss</code>. Builds a per-user{' '}
                <code>MusicLib-Setup-&lt;ver&gt;-win-x64.exe</code> (no admin prompt, bundles .NET 9 + WinUI 3 + LibVLC) and preserves{' '}
                <code>%LocalAppData%\MusicLib</code> and <code>Documents\Music\MusicLib</code>.
              </p>
            </div>

            <div className="rounded-lg border p-3" style={{ borderColor: 'var(--ml-border)' }}>
              <div className="mb-1 flex items-center gap-1.5 font-medium">
                <Terminal className="h-3.5 w-3.5 text-[#00796B]" />
                GitHub Releases CI
              </div>
              <p style={{ color: 'var(--ml-text-muted)' }}>
                Workflow added at <code>.github/workflows/release.yml</code>. Push a version tag (e.g.{' '}
                <code>v0.1.0</code>) to automatically attach the Windows <code>.exe</code> installer, portable <code>.zip</code>, and macOS CLI archives.
              </p>
            </div>

            <div className="rounded-lg border p-3" style={{ borderColor: 'var(--ml-border)' }}>
              <div className="mb-1 flex items-center gap-1.5 font-medium">
                <Laptop className="h-3.5 w-3.5 text-[#00796B]" />
                macOS App (Added)
              </div>
              <p style={{ color: 'var(--ml-text-muted)' }}>
                Native <code>net9.0-macos</code> app added at <code>src/MusicLib.MacApp/</code> using AppKit, <code>AVPlayer</code>, and <code>AVAssetImageGenerator</code> covers, reusing <code>MusicLib.Core</code>.
              </p>
            </div>

            <div className="rounded-lg border p-3" style={{ borderColor: 'var(--ml-border)' }}>
              <div className="mb-1 flex items-center gap-1.5 font-medium">
                <Smartphone className="h-3.5 w-3.5 text-[#00796B]" />
                iOS Compatibility
              </div>
              <p style={{ color: 'var(--ml-text-muted)' }}>
                iOS requires a Mac + Xcode + Apple Developer account. Store the library in the app&apos;s <code>Documents/</code> folder with file sharing enabled so iCloud Drive, Möbius Sync, or Synctrain can sync it.
              </p>
            </div>
          </div>

          <p className="text-[11px]" style={{ color: 'var(--ml-text-muted)' }}>
            Full checklist and commands are saved in <code>docs/install-and-apple.md</code>. First-run folders are created automatically on every new device.
          </p>
        </section>
      </div>
    </div>
  );
}
