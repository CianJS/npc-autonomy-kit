# NPC Autonomy Kit for Unity 6

Add **NPC Autonomy → Autonomous NPC** to an object. Give it a unique Profile Id and one or more Actions with unique Ids. A higher Priority or Affinity makes an eligible action more attractive. Use the same NPC Board on actors competing for the same exclusive Target. A Partner identifies someone remembered by this NPC.

Set **Seconds Per Tick** to 0 when the game owns the clock. Wire Consent Requested and Action Started before calling Step. Each event supplies the action ID and a 64-bit ticket. A successful Consent issues a new ticket. Call Finish with the running ticket once the game has confirmed the outcome. Ignore stale callbacks. Stop movement or animations on Action Cancelled. Use SetAvailable when a target disappears.

CaptureJson stores the NPC alongside your own world save. LoadJson into a fresh component before using it. Restore scene state and availability before Step. The first Step delivers the resumed action with a fresh ticket. Disabling a component cancels its live action and releases its target.

If LoadJson throws on a fresh component, Step returns false until you retry with a valid save. Use a new component to start over.

This package bundles the portable core and requires Unity's Newtonsoft JSON package. Remove any manually copied duplicate DLLs before installing it. Full examples and platform limits are in the repository's docs/engine-adapters.md.
