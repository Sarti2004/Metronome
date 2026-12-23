<a href="https://macro-deck.app/store/com.sarti2004.metronome"><img alt="Open in the Macro Deck Store" src="https://assets.macro-deck.app/branding/Open%20in%20the%20Macro%20Deck%20Store%20Badge%20Dark.png" height="56" align="right"></a>

# Metronome for MacroDeck 3

A simple metronome widget for MacroDeck 3 with tap tempo, adjustable BPM, and click sound selection.

## Features

- Set and fine-tune tempo from 30 to 300 BPM
- Tap tempo to match a beat quickly
- Long-press the play key to count down: enter the number of clicks and press **Run**
- Visual beat indicator and slider-based tempo control
- Choose from built-in click sounds in the widget settings

## Actions
- **Set tempo**: sets the tempo in BPM
- **Start/stop metronome**: choose **Toggle**, **Start** or **Stop**.
- **Count down**: plays a number of clicks (default 4) at the current tempo, then stops.

## Events
- **Count down finished**: fires one beat after the last click of a count down, where the next beat would land. It does not fire if the metronome is stopped first.

## Installation

1. Open Macro Deck on your PC.
2. Go to `Store`.
3. Search for `Metronome`.
4. Click `Install`.

## Credits

This plugin uses Silk.NET OpenAL and the OpenAL Soft native library for audio playback. [MIT License](CREDITS.md)

## License

MIT
