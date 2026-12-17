# Memory Palace

An AI memory palace for PICO headsets. Pick a topic, and Claude chooses its key ideas. Each idea becomes a vivid
object on a plinth along a walking route. Walk the room and pick up the objects to learn them, then take the recall
test: the objects vanish, you name each station, and the plinths light green or red.

Built for the [Build with AI – PICO Space Program](https://pico-space-program.devpost.com/) hackathon (Unity track).

> Work in progress. This README grows into full build, run and judging instructions before submission.

## How it works

- **Claude picks the content, Unity owns the layout.** Claude (Sonnet 5.5) returns the ideas, their order, an
  object for each, the wording and the recall answers as JSON matching
  [`design/palace.schema.json`](design/palace.schema.json). Unity places station N at a fixed spot on an arc
  around you, walked clockwise, so the route is the same every time.
- **Hands only.** Pinch to pick up an object, and it glides back to its plinth when you let go. Pinch or poke
  the panel buttons. No controllers.
- **Always works offline.** Every preset topic has a bundled palace, used when there is no network, no key,
  or the request fails.

## Requirements

- Unity **6000.3.31f1** with Android Build Support
- PICO Unity SDK 6.x (`com.bytedance.pico.xr`, installed through the project's package manifest)
- The official PICO Emulator 6.3, or a PICO headset

## Build and run

_Coming soon: step-by-step build, APK install in the PICO emulator, and a judge testing script._

For live (Claude-generated) rooms during development, see [docs/API_KEY.md](docs/API_KEY.md). Without a key the
app uses its offline palaces.

## Built with

- Unity 6 + PICO Unity SDK, XR Interaction Toolkit, XR Hands
- Claude Sonnet 5.5 via the Claude Messages API (palace generation)
- Claude Code with PICO's agentic tools (pico-cli, Unity MCP) for development

## License

[MIT](LICENSE)
