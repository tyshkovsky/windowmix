# Tab Crossfader privacy policy

Effective for version 0.1.1. Updated 8 December 2026.

Tab Crossfader processes audio from two browser tabs you explicitly assign. Audio stays in the browser's local audio graph and is played through its output device. The extension does not record, upload, sell or share this audio.

The active tab's identifier and title are used to identify a deck. Its URL is checked to ensure it is a supported web tab. Deck state and volume settings are held in memory; they are not sent to a server or saved as browsing history. Releasing decks, closing captured tabs or restarting the browser ends the corresponding capture. Reloading the extension resets its state.

The extension has no analytics, advertising, tracking, remote executable code, microphone access, account registration or payment requirement. It requests only `activeTab`, `tabCapture` and `offscreen`. It does not read website passwords or cookies. The websites you visit and the browser itself have their own privacy policies.

No developer-operated server receives extension data. If you voluntarily file a GitHub issue, GitHub processes the information you provide under its own policy. Avoid including private tab titles, URLs or account details in public reports.

Privacy questions can be raised through the WindowMix repository's issue tracker once the repository is published. A public support/contact destination and stable policy URL must be verified before a store submission.
