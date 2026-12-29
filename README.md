<p align="center"><img src="assets/logo.png" width="96" alt="PadLounge icon: a white gamepad on dark grey"></p>

# PadLounge: a controller launcher for Windows

**PadLounge turns a Windows 10 or 11 PC into something you can run from the sofa with only a game controller.** It has a full-screen, console-style home for your games and apps, and it keeps working after you leave that screen: the same controller moves the mouse, types, switches and arranges windows, changes the volume and shuts the PC down.

It works with Xbox controllers, PS5 DualSense and PS4 DualShock 4 controllers, and compatible controllers from other companies. It is free, open source, one small file (under 1 MB), and it never connects to the internet.

**[Download PadLounge](https://github.com/aminulzisan/PadLounge/releases/latest)** · [Controls](#controls) · [Supported controllers](#supported-controllers) · [Questions](#questions)

![PadLounge home screen on Windows: a row of game tiles over full-screen artwork, with play time, reviews and achievements for the selected game](docs/home.jpg)

<sub>The games in these pictures are made up, and so are their numbers. Their artwork was drawn for this page.</sub>

## What it does

- **Launches your games and apps.** It finds games from Steam, Epic Games, GOG, Ubisoft Connect and Xbox, and apps from the Start menu. You can add anything else yourself.
- **Controls the whole desktop.** The sticks move the mouse and scroll, and the buttons click, go back and open the Start menu, in every normal Windows program.
- **Types anywhere.** An on-screen keyboard made for a controller opens by itself in most text boxes. It has symbols, accents and shortcuts such as copy, paste and undo.
- **Handles windows.** Hold the right trigger to move, resize, snap, maximize, minimize or close the window in front, or to send it to another display.
- **Opens a Control Center over anything.** Press the Xbox or PS button for volume, brightness, media, open windows, screenshots and power.
- **Stays out of the way in games.** While a game runs, PadLounge leaves the controller to the game and only listens for the Xbox or PS button.

| | |
|---|---|
| ![Game library grid in PadLounge with Steam-style cover art, browsed with a controller](docs/library.jpg) | ![Typing with a game controller: on-screen keyboard with button shortcuts on the main keys, and search results next to it](docs/keyboard.jpg) |
| The library | The keyboard |
| ![PadLounge Control Center with volume, brightness, media and power, driven by a controller](docs/control-center.jpg) | ![Controller guide in PadLounge: move, resize, snap and close Windows windows with a gamepad](docs/controls.jpg) |
| The Control Center | The built-in guide to the buttons |

## Install

1. Download `PadLounge.exe` from the [latest release](https://github.com/aminulzisan/PadLounge/releases/latest) and put it in a folder where it can stay.
2. Turn your controller on and open `PadLounge.exe`. There is nothing to install. It needs 64-bit Windows 10 or 11.
3. To go straight to PadLounge after sign-in, turn on **Settings > General > Start with Windows**.

Windows may say that it "protected your PC", because the file is new and not signed. Choose **More info > Run anyway** if you trust it, or [build it yourself](#build-it-yourself) from this code.

This is version 0.9, a first public version. See [what has been tested](#what-has-been-tested).

## Supported controllers

| Controller | How it works |
|---|---|
| Xbox One, Xbox Series X and S, Xbox 360 | By cable, Bluetooth or wireless adapter |
| Xbox-compatible controllers from other companies, and controllers switched to XInput mode | The same way. PadLounge shows the brand when the controller gives it |
| PS5 DualSense and DualSense Edge | By cable or Bluetooth, with vibration. The touchpad moves the mouse |
| PS4 DualShock 4 | By cable or Bluetooth, with vibration |
| PS5- and PS4-compatible controllers from companies such as Razer, HORI, Nacon and PDP | Read directly. They vibrate by cable if they say they can |
| Other USB and Bluetooth gamepads | Read directly. If a button does the wrong thing, **Settings > Controller > Set up the buttons** asks you to press each one once and remembers the answer |

The button pictures on the screen follow the controller in your hands: A, B, X, Y, or Cross, Circle, Square, Triangle.

### What has been tested

PadLounge has been used on a real PC with a third-party Xbox-compatible controller. Everything else in the table was built from the way those controllers are known to report their buttons, and checked with simulated ones, **not yet with the real hardware**. If you have one, please [say how it went](https://github.com/aminulzisan/PadLounge/issues/new), good or bad. Include the controller's name, whether it was on a cable or Bluetooth, and the line in `padlounge.log` that has its name and ends in "connected". That line holds the model number and nothing about you.

## Controls

The Xbox names are used here. On a PlayStation controller A is Cross, B is Circle, X is Square, Y is Triangle, View is Create or Share, and Menu is Options.

### Everywhere, including in games

| Press | To |
|---|---|
| Xbox or PS button | Open the Control Center |
| Hold the Xbox or PS button | Go back to PadLounge |
| View + Menu together | The same as the Xbox or PS button |

### On the PadLounge screen

| Press | To |
|---|---|
| Left stick or D-pad | Move around |
| A / B | Choose / go back |
| Menu | Options for the selected game or app: pin, hide, move between Games and Apps, choose how the controller behaves |
| Y | Search |
| LB / RB | Games / Apps |
| View | Open windows |

### On the desktop and in apps

| Press | To |
|---|---|
| Left stick | Move the mouse. Hold LT for precise movement |
| Right stick | Scroll |
| D-pad | Arrow keys |
| A / X | Left click / right click. Hold A to drag |
| B | Escape |
| Y | On-screen keyboard |
| LB / RB | Back / forward |
| View | Open windows |
| Menu | Enter |
| Left / right stick press | Middle click / Start menu |

You can give each of these buttons a different job in **Settings > Buttons**.

### Moving windows: hold RT

| With RT held | To |
|---|---|
| Left stick / right stick | Move / resize the window |
| D-pad | Snap it to a half or a corner, maximize or minimize |
| A / Y | Maximize or restore / minimize |
| X | Center it |
| B | Close it |
| LB / RB | Send it to another display |

### Typing

| Press | To |
|---|---|
| D-pad or left stick, then A | Type a letter |
| X / Y | Delete / space |
| LT | Hold for a capital letter |
| RT | Enter |
| LB / RB | Move the text cursor |
| View | Symbols, then accents, then shortcuts such as copy, paste, undo and F1 to F12 |

## Questions

### Can I use a PS5 controller on a PC without DS4Windows?

Yes. PadLounge reads DualSense and DualShock 4 controllers itself, so you can use the launcher and the desktop without another program. Your *games* still need to support the controller, through Steam Input or DS4Windows for example, because PadLounge does not turn one kind of controller into another.

### Does it replace the Windows desktop?

No. It is a normal program on top of Windows. Quit it and everything is as it was.

### How does it know that I am in a game?

It treats everything in your Games list as a game, and also any program in exclusive full screen. If it guesses wrong, open the Control Center over that program and change **Controller** to *Mouse* or *Game*. PadLounge remembers your choice for that program.

### The controller still moves the mouse after I leave PadLounge. Can I stop that?

That is how you control the rest of Windows. To stop it for one program, set **Controller** to *Game* in the Control Center while that program is in front. To stop it everywhere, quit PadLounge.

### How is it different from Playnite, Steam Big Picture or AntiMicroX?

- [Playnite](https://playnite.link) is a much deeper library manager, with themes and add-ons. Choose it if organising a big collection matters most.
- **Steam Big Picture** is the easy choice if everything you do is in Steam.
- [AntiMicroX](https://github.com/AntiMicroX/antimicrox) and [Gopher360](https://github.com/Tylemagne/Gopher360) turn a controller into a mouse and keyboard, but have no home screen.
- **PadLounge** joins the two halves: a home screen for games and apps, and control of every window, text box and setting after you leave it.

### Where do the reviews, play time and achievements come from?

From files that Steam already keeps on your PC. Games from other launchers show less. Nothing is sent or downloaded, so PadLounge cannot show things that need the internet.

### Does it slow games down?

It has nothing to draw while you play. It stays open and checks the controller for the Xbox or PS button.

## What it cannot do

- **Administrator prompts and the sign-in screen.** Windows does not let programs like this control them. You need a mouse, keyboard or touch.
- **Programs running as administrator**, such as some installers and Task Manager, ignore the controller until you choose **Settings > This PC > Restart as administrator**.
- **A few games keep reading the controller** while the Control Center is open on top. Pause first.
- **Older games in exclusive full screen** may hide PadLounge's panels. Borderless or windowed full screen avoids it.
- **Other programs that turn a controller into a mouse**, such as Steam's desktop layout or DS4Windows, can make every press count twice. Turn theirs off. For DS4Windows you can instead turn off **Settings > Controller > Read them directly**.

## If something goes wrong

- *The Xbox button opens the Windows Game Bar:* turn off **Settings > This PC > Xbox button also opens Game Bar**.
- *The pointer drifts:* raise **Settings > Controller > Stick dead zone**.
- *A button does nothing or does the wrong thing:* check it in **Settings > Controller > Test the controller**, then use **Set up the buttons**.
- *Start with Windows stopped working:* you moved `PadLounge.exe`. Turn the setting off and on again.
- *You want to start over or remove it:* settings and the log (`padlounge.log`) are in `%LOCALAPPDATA%\PadLounge`. Turn off **Start with Windows**, then delete that folder, and `PadLounge.exe` as well to remove it.

To keep everything in one place, for example on a USB drive, make a folder called `data` next to `PadLounge.exe`.

## Build it yourself

PadLounge is written in C# with WPF, on the .NET Framework 4.8 that comes with Windows. It uses no packages. You need Visual Studio or its free Build Tools.

```powershell
.\build.ps1 -Test
```

The program is then in `dist`. The next test drives a running PadLounge with a simulated controller. It uses invisible windows and sends no real input:

```powershell
.\dist\PadLounge.exe --offscreen --data "$env:TEMP\padlounge-test"
.\build\PadLounge.Tests.exe desktop
```

`.\build\PadLounge.Tests.exe pads` lists the controllers that are connected.

| Folder | Contents |
|---|---|
| `src\Input` | Reading controllers: XInput, DualSense, DualShock 4, compatible ones and other gamepads |
| `src\Control` | Mouse, keyboard, windows, sound, power |
| `src\Library` | Finding games and apps, artwork |
| `src\UI` | Every screen |
| `tests` | Unit tests and the simulated-controller tests |

Bug reports, controller reports and pull requests are welcome.

## Licence

PadLounge is free software under the [GNU General Public License 3.0](LICENSE). The controller model numbers come from SDL, see [THIRD-PARTY.md](THIRD-PARTY.md).

PadLounge is an independent project. It is not made, approved or supported by Microsoft, Sony, Valve or any other company named here. Xbox, PlayStation, DualSense, DualShock, Steam and the other names belong to their owners and are used only to say what PadLounge works with.
