# Authored menu transitions

The native DVD session presents authored media after a button activation, DVD
Menu request, or timed menu continuation. A menu-domain clip can show game
feedback, instructions, or an animation even when it has no buttons. libdvdnav
executes navigation commands as usual. The session streams any video it reaches
and waits for playback completion before continuing to the next screen.

Some menu clips store a single picture for several seconds. For a clip with a
continuous, bounded NAV clock, the encoder holds the last frame through the
authored presentation window. The timing probe leaves the playing VM in place.

This replaces the post-action probe that fast-forwarded through menu video to
the next interactive menu or title. Ordinary animations can now play between
menus. First-play opening-menu discovery and saved-menu checkpoint restoration
retain their existing behavior.

Clients use the existing playback states, completion command, and finite still
deadline. The change requires an updated native helper and works with existing
scan data.

For local verification, run the native checks with
`--menu-feedback-native <config.json>`. Supply the usual helper configuration
(`iso`, `ffmpeg`, and an isolated `output` directory), the `menuButtons`
route ending with the feedback-triggering button, `minimumSeconds` for the
expected clip, and `nextMenuPgc` for the destination menu. The check verifies a
complete playlist before acknowledging playback and follows the authored VM
to the next menu.
