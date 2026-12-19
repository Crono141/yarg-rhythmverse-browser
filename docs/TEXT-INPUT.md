# On-screen keyboard

The on-screen keyboard is its own plugin now: **[Crono141/yarg-onscreen-keyboard](https://github.com/Crono141/yarg-onscreen-keyboard)**. Its design, controls per instrument and stages are in that repo's `docs/DESIGN.md`.

What it means for this plugin: the browse page's search box is a plain text field (`TMP_InputField`). With the keyboard plugin installed, guitar, drums and gamepads can type into it; without it, a computer keyboard or Steam's keyboard still works. The browser has no code dependency on the keyboard.

The search box should update results as the text changes (the keyboard raises the field's change event for every character), waiting for a short pause before each request to a song source so typing never sends more than one request per pause.
