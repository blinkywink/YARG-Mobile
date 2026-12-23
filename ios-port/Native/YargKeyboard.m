// Reads a hardware (Bluetooth or USB) keyboard through Apple's GameController framework.
//
// The Polybar Mini runs Santroller, whose Bluetooth gamepad is a generic HID device that iOS does
// not hand to apps. In Santroller's keyboard mode iOS accepts it, and this passes the key presses to
// PolybarInput.cs. Everything here runs on the main thread: GameController delivers its callbacks on
// the main queue by default, and Unity calls the exported functions from its main loop.
#import <Foundation/Foundation.h>
#import <GameController/GameController.h>

typedef struct
{
    double age;      // Seconds between the key changing and this call
    int32_t key;     // USB HID keyboard usage, the same numbers as GCKeyCode
    int32_t pressed;
} YargKeyEvent;

enum { KEY_COUNT = 256, QUEUE_SIZE = 256, FIRST_KEY = 0x04, LAST_KEY = 0xE7 };

typedef struct
{
    NSTimeInterval time;
    int32_t key;
    int32_t pressed;
} QueuedKey;

static GCKeyboard *currentKeyboard;
static bool keyDown[KEY_COUNT];
static QueuedKey queue[QUEUE_SIZE];
static int queueHead;
static int queueCount;

static NSTimeInterval Now(void)
{
    return NSProcessInfo.processInfo.systemUptime;
}

// When GameController says the last change happened, or now if that makes no sense.
static NSTimeInterval EventTime(GCKeyboardInput *input)
{
    NSTimeInterval now = Now();
    NSTimeInterval time = input.lastEventTimestamp;
    return (time <= now && now - time < 0.25) ? time : now;
}

static void SetKey(int32_t key, bool pressed, NSTimeInterval time)
{
    // A full queue leaves keyDown alone, so the poll below reports the change next time.
    if (keyDown[key] == pressed || queueCount == QUEUE_SIZE)
    {
        return;
    }
    keyDown[key] = pressed;
    queue[(queueHead + queueCount) % QUEUE_SIZE] = (QueuedKey) { time, key, pressed };
    queueCount++;
}

static void Attach(GCKeyboard *keyboard)
{
    if (keyboard == currentKeyboard)
    {
        return;
    }

    for (int32_t key = FIRST_KEY; key <= LAST_KEY; key++)
    {
        [currentKeyboard.keyboardInput buttonForKeyCode:key].pressedChangedHandler = nil;
        SetKey(key, false, Now());
    }

    currentKeyboard = keyboard;
    GCKeyboardInput *input = keyboard.keyboardInput;
    __weak GCKeyboardInput *weakInput = input;
    for (int32_t key = FIRST_KEY; key <= LAST_KEY; key++)
    {
        // Per-key handlers: the keyboard-wide keyChangedHandler may be in use by Unity.
        [input buttonForKeyCode:key].pressedChangedHandler =
            ^(GCControllerButtonInput *button, float value, BOOL pressed)
            {
                GCKeyboardInput *strongInput = weakInput;
                SetKey(key, pressed, strongInput != nil ? EventTime(strongInput) : Now());
            };
    }
}

/// Whether a hardware keyboard is connected.
int YargKeyboard_IsConnected(void)
{
    Attach(GCKeyboard.coalescedKeyboard);
    return currentKeyboard != nil;
}

/// Copies the key changes since the last call, oldest first. Returns how many were written.
int YargKeyboard_Read(YargKeyEvent *events, int capacity)
{
    // The handlers catch every change; this only corrects a key that they missed, such as one
    // released while the app was in the background.
    GCKeyboardInput *input = currentKeyboard.keyboardInput;
    if (input != nil)
    {
        for (int32_t key = FIRST_KEY; key <= LAST_KEY; key++)
        {
            GCControllerButtonInput *button = [input buttonForKeyCode:key];
            if (button != nil && button.isPressed != keyDown[key])
            {
                SetKey(key, button.isPressed, EventTime(input));
            }
        }
    }

    NSTimeInterval now = Now();
    int count = 0;
    while (count < capacity && queueCount > 0)
    {
        QueuedKey next = queue[queueHead];
        queueHead = (queueHead + 1) % QUEUE_SIZE;
        queueCount--;
        events[count++] = (YargKeyEvent) { now - next.time, next.key, next.pressed };
    }
    return count;
}
