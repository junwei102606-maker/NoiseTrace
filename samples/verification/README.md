# Example validation packages: simulated

**Nothing here was measured.** The devices, results and answers are invented, to show what packages and the report made from them look like. Every
package says so in its name, its origin, its device names and its note.

| Package | Shows |
|---|---|
| `simulated-desktop-everything-passed` | a full validation without problems |
| `simulated-laptop-without-microphone` | checks that could not run because nothing was connected |
| `simulated-pc-microphone-refused` | Windows does not let programs use the microphone |
| `simulated-noise-source-confirmed` | a noise test whose source was found by a test: a known answer |
| `simulated-noise-only-a-guess` | a noise test with an opinion of the user: never a known answer |
| `simulated-other-version` | the first PC again with an invented later version, with a warning and an error |

`report-en` and `report-zh-CN` contain the report (`report.html`) and its tables. They count simulated packages, which
`NoiseTrace.VerifyTool` only does when asked to with `--include-simulated`, and are marked accordingly.

Made with `NoiseTrace.VerifyTool make-samples <folder>`.

**以上全部是模拟数据，不是在真实硬件上测得的。** 只用来展示验证包和汇总报告的样子。
