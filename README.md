<p align="center">
  <img src="Catapult.png" alt="Catapult Icon" width="256" height="256">
</p>
<h1 align="center">Catapult</h1>

<p align="start">
  <a href="https://github.com/infpdev/NO-Catapult/releases">
    <img src="https://img.shields.io/github/v/release/infpdev/NO-Catapult?style=for-the-badge" alt="GitHub release">
  </a>
  <a href="https://github.com/infpdev/NO-Catapult/releases">
    <img src="https://img.shields.io/github/downloads/infpdev/NO-Catapult/total?style=for-the-badge" alt="GitHub downloads">
  </a>
</p>

A BepInEx plugin for **Nuclear Option** that adds a catapult launch to carriers. Line up on the short strip, run the pre-launch checks, and release the brake.

---

<p align="center"><b>Video Tutorial</b></p>

<p align="center">
  <a href="https://www.youtube.com/watch?v=j-Fc2fDAGq4">
    <img src="https://img.youtube.com/vi/j-Fc2fDAGq4/maxresdefault.jpg" width="70%" style="max-width: 800px;" alt="Catapult Video Tutorial">
  </a>
</p>

## What it does

- **Alignment guide**: an arrow shows which way to steer, turning from red to green as you line up.
- **Pre-launch checks**: stopped, brake held, full throttle.
- **Deck hold**: keeps the aircraft still on the deck while you hold the brake with at least 10% throttle.
- **Wire pullback**: after an arrested landing, rolls you partway back to make room for a catapult launch. Press the brake to stop it.
- **Launch**: accelerates you down the strip, aiming for 300 km/h before the end.
- **After takeoff**: adds a little nose-up pitch and levels your wings for a few seconds.
- **VTOL and swing-wing**: holds these systems in manual while you launch, then restores your previous setting.

Fixed-wing and VTOL aircraft only. Helicopters are ignored.

## Installation

### Method 1: NOMM (Nuclear Option Mod Manager)

1. Open **NOMM**.
2. Search for **Catapult** and click **Install**.
3. NOMM handles placement and updates automatically.

Recommended for easy installation and automatic updates.

### Method 2: BepInEx (manual)
1. Install **BepInEx 5** for Nuclear Option.
2. Download `Catapult.dll` from the [latest release](https://github.com/infpdev/NO-Catapult/releases/latest/download/Catapult.dll).
3. Drop it into: `<Nuclear Option>\BepInEx\plugins\`
4. Launch the game.

## Usage

Catapult uses the game's own **Brake** and **Throttle** controls. There is nothing new to bind.

1. Taxi onto the carrier's short strip with your gear down. The **CATAPULT** label appears on your HUD.
2. Follow the arrow until it turns into a green circle.
3. Stop, hold the brake and set maximum throttle.
4. Wait for **CATAPULT READY**.
5. Release the brake to launch.

Below 10% throttle, the brake works as normal and the deck hold stays off.

### Requirements

- At least **50 m** of strip ahead
- Within **1 m** of the centreline
- Within **1°** of the strip's direction

### Aborting

**Before launch,** reduce throttle first, then release the brake. Releasing it at **READY** with full throttle launches you.

## Troubleshooting

**No CATAPULT label**<br>
Make sure you're on the short strip, facing along it, with your wheels on the deck.

**Stuck on NOT ALIGNED**<br>
Follow the arrow. If you see a text showing you a value in meters, move that distance forward or backward to get closer to the centreline.

**A check says FAIL**<br>
Do what the message asks. The check passes as soon as the condition is met.

**Debug logging**<br>
Press **F10** to toggle debug logging. When reporting an issue, include the `[Catapult]`, `[Align]` and `[VTOL]` lines from `BepInEx\LogOutput.log`.

## Architecture

```text
Catapult/
│
├── Catapult.csproj           # Project file, references game DLLs + BepInEx
├── Catapult.png              # Mod icon (used by NOMM)
├── infpdev.catapult.json     # NOMNOM manifest (mod id, description, artifact hashes)
│
├── Plugin.cs                 # BepInEx entry point, Harmony bootstrap, F10 debug toggle
├── Catapult.cs               # Deck hold, launch, post-launch nose-up and wings level
├── AlignmentGuide.cs         # Finds the launch strip and measures alignment
├── HudText.cs                # HUD status text and pre-launch checks
├── HudArrow.cs               # Draws the arrow and circle indicator
├── VtolModeLock.cs           # Holds VTOL and swing-wing systems in manual during launch
├── WirePullback.cs           # Rolls the aircraft back after catching a wire
└── Debug.cs                  # Debug log toggle + Info/Warn/Error wrappers
```

## Contributing

Game updates can break mods. The main source files start with a short header listing the game classes and members they depend on.

If something breaks:

1. Open the file that's misbehaving and read the "Check these" list in its header.
2. Decompile `Assembly-CSharp.dll` (with ILSpy or similar) and see whether those members still exist.
3. Patch the code, update the header and rebuild.