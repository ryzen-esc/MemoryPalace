# Setting up a Claude API key for live palaces

Memory Palace can ask Claude to build a room for any topic. That needs a Claude API key.
Without one, the app still works: each topic button builds a bundled offline palace.

The key is read at runtime from a plain text file. It is **never** stored in the Unity
project, the scene, git or the APK, and the app never prints it. Both key locations below
are in `.gitignore`. Requests are billed to the account that owns the key.

## 1. Get a key

Create one in the Claude Console: <https://platform.claude.com/settings/keys>.
Copy it once; the Console won't show it again.

## 2. Save it to a file

Create a text file named `claude_key.txt` that contains only the key, on one line.
Use a text editor rather than `echo`, so the key doesn't end up in your shell history.

## 3a. For Play mode in the Unity Editor

Put the file here (the folder is gitignored):

```
<project>/.secrets/claude_key.txt
```

Alternatively, start Unity with the `ANTHROPIC_API_KEY` environment variable set (Editor only).

## 3b. For the PICO emulator or a headset

Install and launch the app once, so Android creates its data folder, then push the file into it:

```bash
pico-cli files push claude_key.txt /sdcard/Android/data/com.ryzenesc.memorypalace/files/claude_key.txt --device emulator-5554
```

(`com.ryzenesc.memorypalace` is the app's current package id; change it in the path if the
package id changes. With plain adb: `adb push claude_key.txt <same remote path>`.)

Restart the app. Pressing a topic now shows "Building your palace..." and then a room built live by Claude.

To remove the key from the device:

```bash
pico-cli files rm /sdcard/Android/data/com.ryzenesc.memorypalace/files/claude_key.txt --device emulator-5554
```

## What the app sends

`POST https://api.anthropic.com/v1/messages`: model `claude-sonnet-5-5` (a field on
`ClaudePalaceClient`), the system prompt from `design/prompt.md`, and structured output
constrained to `design/palace.schema.json`. If anything fails (no key, no network, timeout,
API error, unusable reply), the app builds the offline palace for that topic instead and says why
on the panel.

## For judges

The APK ships without a key, so judges see the offline palaces unless they add a key as above.
