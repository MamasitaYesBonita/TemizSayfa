<p align="center"><img src="docs/logo.png" alt="Temiz Sayfa" width="560"></p>

# Temiz Sayfa (Clean Slate)

**A free, open-source gambling blocker whose key is held by a friend you trust.**

Temiz Sayfa ("clean slate" in Turkish) started as a personal tool written by someone fighting a gambling addiction. It makes reaching gambling sites hard in a weak moment, and hands the key to a trusted person.

- **Browser-independent blocking** on Windows and Android: every DNS request goes through a local filter (340k+ known gambling domains, updated daily, plus keyword rules with exceptions for innocent words).
- **Friend holds the key:** a one-tap Telegram invite links a trusted friend. Unlock codes for false positives, the uninstall code (after a 24-72h cooling-off period) and tamper alerts all go to that friend.
- **Hard to switch off:** on Windows even an administrator cannot stop or delete the services; on Android an accessibility guard locks the settings screens that could disable it.
- **No central server, no data collection.** Messages go through your own Telegram bot; the optional alarm server runs on your own free Cloudflare account.

The user interface is currently Turkish only. Translations are welcome.

Setup guides (Turkish): [Windows](docs/KURULUM-WINDOWS.md) · [Android](docs/KURULUM-ANDROID.md) · [Alarm server](docs/ALARM-SUNUCUSU.md)

**Honest limitations:** a determined administrator can eventually bypass any local software; the goal is to make it slow and visible. Self-tunnelling VPNs and Tor are not blocked on Windows yet; Android safe-mode boots are reported to the friend afterwards rather than prevented.

If you are struggling with gambling, please also reach out to a local helpline. This tool supports, but does not replace, professional help.

License: [MIT](LICENSE). Gambling domain list from [The Block List Project](https://github.com/blocklistproject/Lists).
