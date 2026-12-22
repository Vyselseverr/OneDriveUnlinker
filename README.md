# OneDriveUnlinker

A tiny (~36 KB), zero-dependency Windows 10 & Windows 11 desktop utility that **safely rescues your Desktop, Documents, Pictures, Music, Videos, and Downloads folders from OneDrive back onto your local disk (`C:\Users\<you>\...`) with zero file deletion**.

![OneDriveUnlinker Preview](assets/preview.png)

---

## The Problem It Solves

Windows 10 and Windows 11 aggressively push **OneDrive Known Folder Move (KFM)**, silently redirecting your standard shell folders (`C:\Users\<you>\Desktop` and `Documents`) inside `C:\Users\<you>\OneDrive\...`.

If you simply unlink or uninstall OneDrive manually without fixing Windows' `User Shell Folders` registry bindings and hydrating cloud-only placeholders first:
- Your desktop icons and `Documents` appear to "vanish",
- Apps, games, and scripts continue saving into dead `OneDrive\Documents` paths, or
- Cloud-only placeholder files fail to open offline.

**OneDriveUnlinker** automates the entire recovery safely and non-destructively in one click.

---

## Features & Safety Guarantees

- **100% Non-Destructive (Zero Deletions)** — Copies files using `robocopy /E /COPY:DAT /DCOPY:T /XJ` back to your standard `%USERPROFILE%` folders and never deletes a single file from OneDrive or the cloud.
- **Cloud-Only File Hydration** — Ensures OneDrive is briefly running during the copy step so Files On-Demand placeholders download cleanly onto your local drive before unlinking.
- **Automatic Registry Backup (`.reg`)** — Exports `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders` to `%APPDATA%\OneDriveUnlinker\Backups\` before modifying any folder paths, so every change is 1-click reversible.
- **Low Disk Space Guard** — Measures total bytes to migrate against available local disk space (enforcing a `+2 GB` safety margin) before starting.
- **Clean Shell Relinking** — Updates `SHSetKnownFolderPath` (`shell32.dll`), `User Shell Folders`, and `Shell Folders`, and restarts `explorer.exe` cleanly so Windows immediately uses your local folders.
- **Optional OneDrive Cleanup & Update Blockers:**
  - Stop OneDrive & remove auto-start on boot.
  - Unpin the OneDrive icon from the File Explorer left navigation sidebar.
  - Block future Windows Updates from silently re-enabling OneDrive Folder Backup (`DisableFileSyncNGSC` & `KFMBlockOptIn` policy).
  - Optional full uninstall of Microsoft OneDrive.
- **Single-File Source, No SDK Required** — Compiles in 1 second with the `.NET Framework 4.x` C# compiler (`csc.exe`) built into every Windows 10/11 PC.

---

## Download

Download the standalone `OneDriveUnlinker.exe` (`~36 KB`, no installation required) from **[Releases](https://github.com/Vyselseverr/OneDriveUnlinker/releases/latest)** and double-click to scan your folders.

---

## Build from Source (1 Second, No SDK Required)

```bat
git clone https://github.com/Vyselseverr/OneDriveUnlinker.git
cd OneDriveUnlinker
build.bat
```

Produces a standalone `OneDriveUnlinker.exe` with zero external DLLs.

---

## Türkçe Özet

**OneDriveUnlinker**, Windows 10 ve Windows 11'in Masaüstü, Belgeler ve Resimler gibi kullanıcı klasörlerini zorla OneDrive içine taşımasını **hiçbir dosya silmeden** güvenli şekilde geri alan `~36 KB` boyutunda tek dosya bir araçtır. İşlem öncesinde boş disk alanını kontrol eder, `User Shell Folders` kayıt defteri yedeğini (`.reg`) alır, buluttaki dosyaları yerel `C:\Users\<kullanıcı>\...` klasörlerine kopyalar, Windows klasör bağlantılarını yerel diske döndürür ve isteğe bağlı olarak OneDrive'ı başlangıçtan/kenar çubuğundan kaldırır.

---

## License

[MIT](LICENSE)
