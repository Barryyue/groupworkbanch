# Installer languages

`installer.iss` localizes the Windows setup wizard to English and Simplified Chinese.

| Language | Messages file | Source |
| --- | --- | --- |
| English | `compiler:Default.isl` | shipped with Inno Setup |
| 简体中文 | `languages\ChineseSimplified.isl` | vendored here |

## Why 简体中文 is vendored

The Inno Setup translations page lists Simplified Chinese as official, but the released compiler does
not ship it: a clean Inno Setup 6.7.4 install contains 29 files under `Languages\` (Arabic … Ukrainian,
including Thai) and none of them is Chinese. The same is true for Traditional Chinese, which exists
only on `issrc` main and is rejected by every released compiler, so the wizard has no `zh-TW` yet.
The app UI itself ships all three languages (`Localization.Strings`).

`ChineseSimplified.isl` here is the unmodified file as distributed with Inno Setup 6.7.x (header
records the maintainer). It is used only to render the installer UI.

## Refreshing the vendored file

Copy the file from a working Inno Setup install (`<install dir>\Languages\ChineseSimplified.isl`),
then compile once to prove the compiler accepts it — Inno Setup rejects a language file whose message
set does not match the compiler version:

    ./scripts/package.ps1 -Runtime win-x64 -Version 0.0.0 -SkipPublish

The release workflow pins Inno Setup 6.7.4 (`is-6_7_4` on jrsoftware/issrc), which is the version this
file is verified against.
