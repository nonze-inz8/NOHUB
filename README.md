# NOHub — Mod Manager & Registry for Nuclear Option

[![Latest Release](https://img.shields.io/github/v/release/nonze-inz8/NOHUB?color=f97316&label=NOHub%20App)](https://github.com/nonze-inz8/NOHUB/releases/latest)
[![Web Catalog](https://img.shields.io/badge/Web%20Catalog-Live-22c55e)](https://nonze-inz8.github.io/NOHUB/)
[![Platform](https://img.shields.io/badge/Platform-Windows-3b82f6)](#quick-start)
[![Security](https://img.shields.io/badge/Security-Automated%20Checks-ef4444)](#security--trust)

**NOHub** is an open-source, automated **Mod Manager**, **Web Catalog**, and **Mod Registry** for **Nuclear Option** (BepInEx 5 / Blueprinter).  
It is designed to make finding, installing, and publishing mods fast, clean, and safe without manual review delays.

- 🌐 **Web Catalog:** [nonze-inz8.github.io/NOHUB](https://nonze-inz8.github.io/NOHUB/)
- ⬇️ **Desktop App (Windows):** [Download Latest Release](https://github.com/nonze-inz8/NOHUB/releases/latest)
- 📦 **Submit / Update a Mod:** [Open NOHub Website → Submit Mod](https://nonze-inz8.github.io/NOHUB/)
- 📘 **Author Guide (PDF):** [Download NOHub_Author_Guide.pdf](https://nonze-inz8.github.io/NOHUB/NOHub_Author_Guide.pdf)

---

## What Is NOHub?

NOHub brings three parts together in one automated ecosystem:

1. **Web Catalog (GitHub Pages)** — Browse mods right in your browser with search, category filters, game version compatibility, AI-assistance filters, popularity sorting, and a **What's New** feed updated every 30 minutes.
2. **Windows Desktop App (`NOHub.exe`)** — A lightweight desktop manager for one-click installs, updates, mod toggling, profiles, local file drag-and-drop, and built-in safety checks.
3. **Automated Registry** — Mod authors submit, update, customize, or remove their mods directly from the **NOHub Website** via **Submit Mod**. Approved submissions are queued and published automatically in 30-minute cycles.

---

## Key Features

| Area | Capabilities |
| :--- | :--- |
| **Mod Management** | One-click Install, Update, Enable/Disable, and Remove; **Play (Modded)** & **Play (Vanilla)** launch buttons. |
| **Core Runtimes** | Easy setup and status checks for **BepInEx 5** and **Blueprinter**. |
| **Multi-Registry** | Supports **NOHub Official**, **NOMNOM Community**, and custom repositories side by side with clear source badges. |
| **Profiles & Sharing** | Switch between mod profiles and **Export / Import** loadouts to share identical modpacks with friends. |
| **Discovery & Feed** | Filter by category (`Vehicles`, `Weapons`, `UI/HUD`, `Sound`, `Maps`, `Scripts`, `Server`, `Other`), game version, download trends, and **AI Assistance** tags. |
| **Utilities** | Local drag-and-drop mod installer, integrity verification, and one-click **Open Game Log**. |

---

## Security & Trust

NOHub focuses on keeping the catalog clean with multiple independent layers of automated protection:

- **Automated Pre-Publish Checks:** Every submission to the official catalog is automatically verified before it appears on the website or in the app.
- **Built-in App Protection:** The desktop app performs its own independent safety checks during installation — especially when installing mods from third-party repositories or local files.
- **Continuous Catalog Maintenance:** Every 30 minutes, the system checks listed mods in the background, automatically removing dead links or deleted repositories and flagging tampered releases.
- **Fast Moderation:** If a suspicious or malicious mod is ever reported or detected after release, it can be rapidly removed from the catalog and blocked in the app.

> **Note:** While NOHub's automated checks significantly reduce risks, no automated system can guarantee 100% safety for third-party game mods. Always pay attention to trust badges and source repositories before installing.

---

## Quick Start

### For Players
1. Download the latest `NOHub-vX.X.X-win-x64.zip` from [Releases](https://github.com/nonze-inz8/NOHUB/releases/latest) and extract it into its own folder.
2. Run `NOHub.exe` — your *Nuclear Option* folder is detected automatically (or you can pick it in **Settings**).

> **Windows SmartScreen Note:** Because NOHub is an independent, open-source project without a paid code-signing certificate yet, Windows SmartScreen may show *"Windows protected your PC / Unknown publisher"* on first launch. Click **More info → Run anyway**. You can verify the downloaded file's integrity against `SHA256SUMS.txt` attached to every release.

3. Install **BepInEx** and **Blueprinter** from the Catalog if you don't have them yet.
4. Browse **Catalog** or **News**, install mods in one click, and launch with **Play (Modded)** or **Play (Vanilla)**.

### For Mod Authors
1. Host your mod's source code on GitHub and upload your compiled mod file to **GitHub Releases**.
2. Open the [NOHub Website](https://nonze-inz8.github.io/NOHUB/) and click **Submit Mod**:
   - **Submit New Mod** — registers your mod and locks ownership to your GitHub account.
   - **Update Existing Mod** — publishes a new version (only the original author can update their mod).
   - **Customize Mod** — updates your mod's description, media, or 3D preview without releasing a new version.
   - **Remove Mod** — cleanly removes your mod or a specific version from the catalog.
3. Our bot checks the submission automatically and publishes approved mods in the next **30-minute update window**.
4. Read the full step-by-step instructions in the [Author Guide (PDF)](https://nonze-inz8.github.io/NOHUB/NOHub_Author_Guide.pdf).

---

## Mod Submission Policy

NOHub keeps publishing rules simple, creator-friendly, and transparent:

1. **Clean & Open-Source / Source-Available**
   - All mods submitted to the NOHub Official registry must be malware-free and have **Open-Source** or **Source-Available** code hosted on GitHub alongside their Releases.
2. **Assets, Models & Intellectual Property**
   - **Mod authors are solely responsible** for the code, 3D models, textures, audio, and any other assets used in their mods.
   - NOHub does not check where third-party assets originate. However, if a copyright or rights holder submits a valid complaint, the mod will be **temporarily disabled** until the conflict is resolved.
3. **Multiplayer & Gameplay-Altering Mods (Cheats)**
   - Uploading mods that give an unfair advantage in multiplayer (e.g., altering spawns, funds, ammo, fuel, auto-locking, or revealing hidden targets) is **strongly discouraged**, though not strictly banned.
   - If you choose to publish one, you **must clearly state** in the description that it is for **Singleplayer / Host-Approved private sessions only** and **must not be used in public multiplayer**.
4. **AI Assistance Disclosure**
   - Mods created with **AI Assistance** (AI-generated assets/textures/audio, significant AI-written code, or AI-assisted assembly/build workflows) **must be tagged** as AI-assisted so players can filter transparently.
5. **No Silent File Swapping**
   - Published versions are fixed. Replacing a release file after approval is not allowed and will trigger automatic removal.

---

## Transparency Notice

NOHub is an **Open-Source** community project created by **Nonze** (`@nonze-inz8`) with **AI-assisted development**.  
NOHub is an independent community tool and is not officially affiliated with Shockfront.
