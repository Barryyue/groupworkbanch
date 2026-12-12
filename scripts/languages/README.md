# Installer languages

`installer.iss` localizes the Windows installer to the three UI languages the app itself ships
(`zh-CN`, `zh-TW`, `en-US`).

| Language | Messages file | Source |
| --- | --- | --- |
| English | `compiler:Default.isl` | shipped with Inno Setup |
| 简体中文 | `compiler:Languages\ChineseSimplified.isl` | shipped with Inno Setup 6.5.0+ |
| 繁體中文 | `languages\ChineseTraditional.isl` | copied from the official translation set |

## Why 繁體中文 is vendored

Traditional Chinese is listed as an official Inno Setup translation
(<https://jrsoftware.org/files/istrans/>), but the released compiler does not bundle it yet — Inno
Setup 6.7.4 installs 29 language files under `Languages\` without `ChineseTraditional.isl`. The
file here is the unmodified upstream one:

    https://raw.githubusercontent.com/jrsoftware/issrc/main/Files/Languages/ChineseTraditional.isl

Its header records the maintainer (GoneTone) and the translators it is based on. It is distributed
as part of `issrc` under the Inno Setup license and is used here only to render the installer UI.

## Refreshing the vendored file

Re-download the file above, then compile once to prove the compiler accepts it — Inno Setup rejects
a language file whose message set does not match the compiler version:

    ./scripts/package.ps1 -Runtime win-x64 -Version 0.0.0 -SkipPublish

If the compiler gains a bundled Traditional translation, delete this folder and switch the
`[Languages]` entry back to `compiler:Languages\ChineseTraditional.isl`.
