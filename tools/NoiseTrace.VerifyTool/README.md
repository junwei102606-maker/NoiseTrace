# NoiseTrace.VerifyTool

Collects validation packages (`.ntverify`) that users have sent, and counts what they say. It runs on one PC, needs no account, no network and no
other program, and never sends anything.

## Use

1. Put the packages into a folder. ZIP files with packages in them are fine too.
2. Drop the folder onto `NoiseTrace.VerifyTool.exe`.
3. Open the report it names: `NoiseTrace-packages\report\report.html` next to the program.

Dropping the same folder again changes nothing, so new packages can simply be added to it.

| Command | |
|---|---|
| `import <files or folders>` | the same as dropping them |
| `report` | writes the report again, for example with `--language zh-CN` |
| `list`, `show <id>` | all packages; everything one of them contains |
| `check <file>` | is it valid, and what is in it? Adds nothing |
| `export-feedback` | noises whose source is known, as a CSV file |
| `remove <id>` | deletes a package and the numbers made from it, for example when its sender asks for it |

`help` shows all options and exit codes. With `--data <folder>` the collection can be kept anywhere, for example in a backed-up folder.

## What is where

- `packages`: the files as they came, named after the fingerprint of the run and the check sum of the file. **This is the only folder worth a backup.**
- `index.json`: a table of contents. It is made again from the packages whenever it is missing or does not fit.
- `report`: the page and its tables. The CSV files have the same column names in every language.

## How it counts

- There is no number of a device in a package, on purpose. Processor, graphics cards, memory and type of PC together are taken for one device. Two PCs of
  the same model look like one, a PC with a new graphics card looks like two.
- Every device counts once per check, with its newest result. The list of problems uses all packages.
- Not connected, no permission, not supported, not run and not judged are "no result" and never count as passed.
- No percentage below five devices.
- Simulated packages, and simulated parts of real ones, count nowhere unless `--include-simulated` is given. The report is then marked in violet.
- An answer of a user is a known source only after a test, a repair, or when the source was known beforehand. Guesses are listed apart. Neither
  is a measurement of how often NoiseTrace is right: people choose what they send.

The report and its tables repeat nothing that users have written, so they can be shown to others. `known-answers.csv`, `show` and the packages do contain
such texts, and sometimes sound with voices: keep them to yourself.

Everything in a package was written by somebody else. The tool checks size, format, version and fingerprint, and treats all texts as text.
A fingerprint finds damage and repeats; it does not prove who made a package.

## For developers

It refers only to `NoiseTrace.Verification` and `NoiseTrace.Core`; the words of the checks come from the text tables of the other modules. A new check or a new
version needs no change here. `make-samples <folder>` writes the simulated examples in `samples/verification`; run it again when a test says that they
are out of date. The format is described in `docs/VERIFY_FORMAT.md`.

---

## 中文简介

收集用户发来的验证包（`.ntverify`）并汇总结果。完全在本机运行，不需要账号或网络，也不会上传任何内容。

1. 把验证包放进一个文件夹，装有验证包的 ZIP 文件也可以。
2. 把文件夹拖到 `NoiseTrace.VerifyTool.exe` 上。
3. 打开程序提示的报告：程序旁边的 `NoiseTrace-packages\report\report.html`。

重复导入同一个文件夹不会产生任何变化。界面语言默认与 Windows 相同，也可以加上 `--language zh-CN`。输入 `help` 可以查看全部命令。
需要备份的只有 `packages` 文件夹，其余内容都能重新生成。
