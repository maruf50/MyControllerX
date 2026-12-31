# MyControllerX

A Windows app that detects your controller and lets you remap and tune it.

- **Buttons:** make any button act as another controller button, a trigger, a key, a mouse click or the scroll wheel, or do nothing. Each can have turbo or toggle.
- **Sticks:** deadzone (circle or cross), full-output point, anti-deadzone, response curve, inversion. A stick can also act as the other stick, D-pad, WASD, arrow keys or mouse.
- **Triggers:** the same tuning, plus a digital mode that switches from 0% to 100% at a point you choose.
- **Profiles:** as many as you like, saved automatically.

It reads Xbox, PlayStation, Switch Pro and most generic pads.

## Run

Open `dist\MyControllerX.exe`, connect the controller and press **Start remapping**.

Needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) and, for controller output, the
[ViGEmBus driver](https://github.com/nefarius/ViGEmBus/releases/latest).

## Good to know

- Games receive the changes through a virtual Xbox 360 controller. The real one stays visible, so a game may react
  twice or pick the wrong one. [HidHide](https://github.com/nefarius/HidHide/releases/latest) hides the real one;
  the Output tab has the steps.
- Key and mouse output does not reach programs running as administrator unless MyControllerX is too.
- Some online games' anti-cheat systems object to virtual controllers or simulated input. Check the game's rules.
- Profiles are in `%APPDATA%\MyControllerX\profiles`. Use `--data <folder>` to keep them elsewhere.
- For a pad whose layout is unknown, put an SDL `gamecontrollerdb.txt` in `%APPDATA%\MyControllerX`.

## Develop

```powershell
dotnet test --filter "Category!=Hardware"   # mapping and profile tests
dotnet test --filter "Category=Hardware"    # full loop through a virtual controller; needs ViGEmBus
dotnet publish src/MyControllerX -c Release -o dist
```

`Core/MappingEngine.cs` holds the mapping logic with no I/O, `Core/ControllerService.cs` runs the
read, map and send loop, and `UI/` is the interface.
"# MyControllerX" 
