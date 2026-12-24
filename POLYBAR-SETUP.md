# YARG on iPhone with a Polybar Mini

## 1. Set up the Polybar (once, on a PC over USB)

iOS ignores the Polybar's normal Bluetooth gamepad mode, so it has to act as a keyboard.

1. Plug it in and open the Santroller configurator that matches its firmware
   ([Santroller](https://santroller.com) or [Santroller 2](https://dev.santroller.com)).
   **Save a backup of its current config first**, so you can go back to PC/console use.
2. Set the emulated device to **Keyboard / Mouse**, with Bluetooth on.
3. Map the inputs to these keys and save:

| Polybar | Key | Also accepted |
|---|---|---|
| Green, Red, Yellow, Blue, Orange | 1, 2, 3, 4, 5 | A S J K L, D F J K L, F1-F5, numpad 1-5 |
| Strum up / down | Up / Down arrow | |
| Star power (and tilt) | Backspace | Space, H |
| Start / pause | Enter | |
| D-pad left / right | Left / Right arrow | |
| Whammy, if you add one | ; | |

4. On the iPhone, pair it in **Settings > Bluetooth**. To test it, open Notes and press the frets:
   you should see 12345.

## 2. Play

Open YARG and press any fret. A message says which profile the Polybar was connected to. There is
nothing to set up in the game. Until you have it, you can play by tapping the highway.

If the notes feel early or late, run the calibration in YARG's settings: Bluetooth adds a little delay,
and Bluetooth headphones add a lot.

## 3. Songs

Copy song folders or `.sng` files to **Files > On My iPhone > YARG > Songs** and go back to YARG.
New songs are added by themselves. Unzip `.zip` files first by tapping them in Files.

## 120 fps

On by default. Low Power Mode and **Settings > Accessibility > Motion > Limit Frame Rate** both hold the
iPhone to 60. To check, turn on the FPS counter in YARG's Graphics settings.
