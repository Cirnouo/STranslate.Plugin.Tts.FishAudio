# Documentation policy

The project overview is available in all seven plugin UI languages. The Simplified Chinese overview is `README.md` at the repository root. Translations live in `.github/` as `README.zh-TW.md`, `README.en.md`, `README.ja.md`, `README.ko.md`, `README.ru.md` and `README.tr.md`. Keep the project icon, badges and language switcher on each page. Match screenshots to the reader’s interface language. Choose clear character portraits for voice examples and keep their published names intact. Only the Simplified and Traditional Chinese overviews require voice titles consisting solely of the character name. The other five overviews may show titles with language, series or other descriptive text. Store localized images directly in `docs/assets/<tag>/` using the BCP 47 tags `zh-CN`, `zh-TW`, `en`, `ja`, `ko`, `ru` and `tr`. Keep shared assets such as `docs/assets/icon.svg` at the top level of `docs/assets/`.

The five guides under `docs/user-guide/` cover Simplified Chinese, Traditional Chinese, English, Japanese and Korean using the same README filenames. Link to the matching guide when available. Label links to the English guide in the Russian and Turkish overviews. Simplified Chinese supplies the common structure. CHANGELOG prose is Chinese. Write other maintenance documentation in English, preserving quoted requests, responses and source material in the original language.

For visual consistency, omit sentence-final full stops (`。` or `.`) in the two Chinese project overviews, `README.md` and `.github/README.zh-TW.md`. This applies to paragraphs, list items, table cells, callouts, captions and image descriptions. Split long passages into shorter lines where needed. Preserve dots within URLs, filenames, code, versions and numbers. This rule does not extend to the user guides.

| Location | Purpose |
|---|---|
| Root `README.md` and `.github/README.<tag>.md` | Plugin overviews in seven languages. |
| `docs/user-guide/README*.md` | Setup and configuration guides in five languages. |
| `.github/CONTRIBUTING.md` | The designated English unified developer and contribution entry; links to canonical policies/specs rather than duplicating them. |
| `.github/CODE_OF_CONDUCT.md`, `.github/SECURITY.md`, `.github/SUPPORT.md` and `.github/ISSUE_TEMPLATE/` | Community conduct, human vulnerability reporting, support routing and public issue intake. Keep report routes consistent with actual repository settings; do not invent contact details, support windows or response deadlines. |
| `CHANGELOG.md` | Chinese user-visible net changes under Unreleased and immutable historical release sections. |
| `docs/glossary.md` | Canonical domain terms without implementation recipes. |
| `docs/specs/` | Current implemented behavior, ownership, compatibility and known limitations. |
| `docs/policies/` | Reusable maintenance, evidence and verification rules. |
| `docs/adr/current/` | Decisions with active constraints, including explicitly scoped amendments. |
| `docs/adr/history/` | Superseded decisions and the rationale needed to understand them. |
| `docs/adr/README.md` | Complete numbered ADR register and replacement relationships. |
| `docs/references/` | English provider API/SDK contracts, source versions and representation limits, separate from implemented product behavior. |
| `docs/evidences/` | Dated, sanitized reproducible observations and raw evidence; original request/response language is preserved. |
| `docs/assets/` | Shared media and language directories for localized images. |

Keep facts in their appropriate home. A provider may support a format or endpoint that the plugin does not implement. A successful metadata GET does not establish synthesis, decoder, playback or billing behavior. A proposed design, experiment, unmerged branch or test fixture must not be described as a shipped feature.

Every specification states its implementation baseline and links to relevant code and tests. Update it in the code change that changes behavior. Use explicit labels for current behavior, limitations, proposals and observed provider behavior; do not mix them in one normative paragraph.

ADR numbers are permanent and never reused. Move a fully replaced record to history, preserve its rationale and add successor links in both directions. A partially amended decision stays current with a precise current interpretation; identify which date, format rule or ownership detail was replaced. Do not classify decisions solely by their age.

Maintain relative repository links and preserve existing inbound anchors when moving a document. Cite immutable upstream source revisions or versioned packages for precise API assertions. Keep personal machine paths, temporary output, credentials, full signed media URLs, local tool state and conversation transcripts out of reusable documents.

Do not create a second glossary or copy policy text into each specification. Link to the canonical document. Existing historical references to removed symbols or contributor files are provenance and must be labeled as such, not turned into requirements to restore those files.

Keep task-specific plans, review notes and session task lists in ignored local workflow state or outside the checkout. A skill's default output path does not define the repository's documentation layout or authorize a tracked tool-specific directory such as `docs/superpowers/`. Before delivery, remove completed-task planning artifacts from maintained documentation, retain lasting implementation facts and decisions in their canonical specs, policies or ADRs, and check references to removed files.

Published changelog sections describe the version that shipped. Follow the [release policy](releases.md#changelog-editing-workflow) before editing CHANGELOG: verify the latest published stable baseline, use canonical English category headings with Chinese prose, and record cumulative net changes rather than development iterations. Do not retroactively rewrite a published section to describe a later refactor. Historical release checks must not require Unreleased to remain empty. Verify the final documentation state after the last edit, including changelog updates, under the [verification policy](verification.md).

## Maintaining the project overviews

Start with the [Simplified Chinese overview](../../README.md) for structure. Use [CONTRIBUTING](../../.github/CONTRIBUTING.md#prepare-and-build) for the Windows environment and the [renderer guide](../../tools/FishAudioReadme/README.md) for commands and troubleshooting.

- **Images only.** Render to staging and compare the affected scenes in all seven languages. Replace only images that show a changed control or need a visual correction. Keep the existing filenames, links, explanatory text and layout unless the pictured behavior or alternative text also changed.
- **Product copy.** Check the visible behavior and each language’s [UI strings](../../STranslate.Plugin.Tts.FishAudio/Languages/) before translating. Keep feature summaries brief. Match the adjacent heading, short instruction and localized screenshot when adding a usage example. Describe the full guide for new services and pending new tips after upgrades without promising a fixed step count.
- **User guides.** When a change affects setup, choices, costs or recovery, update the five detailed guides for the same user tasks. Keep their links and inbound anchors working. Preserve the English-guide labels in Russian and Turkish.

Keep the centered identity, language switcher, badges, section order and historical anchors. Retain current announcements between the feature list and installation, with the mainland network warning first in Simplified Chinese only. Follow [DD-029](../adr/current/DD-029.md) for placement. The announcement count changes when an offer ends or guidance is retired.

The wide and narrow banners combine light and dark views of the same selection and results, with an empty search field. Use the same split view with the background for each theme. Provide light and dark versions of each screenshot and gallery. Use GitHub’s theme fragments on the enclosing image links so the overview follows the reader’s GitHub theme. Keep the examples’ published names and language tags, their portraits and the corresponding Voice ID table aligned. The localized `voices.svg` galleries are static artwork. Their speaker symbols are decorative. Edit those galleries and the shared icon separately from WPF captures.

Before submitting, review the seven overviews in light and dark themes at 900 and 360 pixels of content width. Verify the narrow banner switch, image decoding, local targets, anchors, alternative text, text direction, Markdown emphasis, table widths and the expanded ID list. Inspect popup positions, flags, portraits, selected rows and localized labels at full size for clipping. Check the final diff for unrelated media changes and keep local preview files, machine paths, temporary asset locations and session material out of the repository.

## User guidance boundaries

Organize guides around user tasks: first reading, choosing a voice, understanding model/cost choices, adjusting speech, selecting a format and recovering from failure. Lead with the next useful action, keep optional setup after the first successful path, and use short steps or compact comparison tables where they reduce reading effort. Keep the five guide versions aligned in tasks and consequences rather than forcing a line-for-line translation.

Explain information the reader needs to act or decide: prerequisites, cost and cancellation limits, local-only favorites, meaningful defaults/ranges, non-obvious interactions and concrete recovery steps. A short instruction can explain how to use the arrow keys for fine adjustments on a focused slider. Intuitive icons do not need an inventory of glyph shapes, button borders or accessibility labels. Keys and Voice IDs normally come from copy/paste, so direct readers to the official source and explain recovery rather than teaching their character grammar.

Do not turn a user guide into a UI state machine or developer contract. Keep rendering matrices, cache partitions/TTL, callback generations, schemas, transport fields, buffer sizes, test expectations and storage layouts in their canonical English specs, policies or references. Preserve useful user consequences without those implementation details. Troubleshooting states an action that helps the affected task and distinguishes different causes; it must not recommend deleting valid settings or favorites for temporary network problems. Scope free-only precautions to readers who require zero spending without implying that paid use is unavailable.

Preserve existing inbound anchors, cost/network facts and the approved README layout when rewriting guidance. Render-check Markdown emphasis and tables in every language, including CJK punctuation boundaries, and verify links. A screenshot or fixture is not a reason to document all visible controls.

## Instruction progressive disclosure

Read this section before editing maintained AGENTS/Skill instructions, their instruction references or their loading/layout rules. It adapts the [reference repository's progressive-disclosure policy](https://github.com/Cirnouo/debugging-cdp-targets/blob/859808b66a7cf691f34a12344b209feee384c705/docs/policies/documentation.md#instruction-progressive-disclosure). Applying that practice to AGENTS is local repository policy, not a requirement attributed to an upstream Skill format.

Keep a usable entry, with the common workflow and critical cross-task boundaries inline. Root AGENTS owns ordinary preservation, formatting, authorization, branch basics, architecture/security, toolchain and verification boundaries. CONTRIBUTING is the human setup and contribution entry. Neither is a substitute for the other, and neither should duplicate complete domain procedures. Applicable ancestor and local AGENTS instructions accumulate; a local file does not replace its parents.

Move details because they are conditional and have a clear canonical owner, not to satisfy a word, line, byte or token target. Do not turn AGENTS into a pure index, split a complete procedure across tiny prerequisite files, preload every policy at startup, or create competing rule catalogues. A brief common guardrail may link to a complete owner without copying its procedure.

Every conditional owner must be directly reachable from the entry and have an explicit before-use trigger naming the operation and timing: for example, before editing CHANGELOG, changing streaming playback or creating/editing a PR. Read the owner before the governed action or preparation. A navigation list alone is insufficient. Reuse an already-read owner while it remains current.

Use `docs/policies/` for normative repository rules, `docs/specs/` for current implemented behavior, ADRs for decision rationale and `docs/glossary.md` for shared terms. C# coding conventions belong in policies; the behavior of a particular C# subsystem belongs in its domain spec. Provider contracts belong in `docs/references/`; captured observations belong in `docs/evidences/`. Keep future documentation media in `docs/assets/`. Do not move factual provider research into a second set of instruction references merely to imitate another repository's directory names.

When instruction ownership or links change, check the direct entry-to-owner links, triggers, overlapping obligations and preserved historical pointers. Keep reusable instructions independent of a specific workstation, agent session or private artifact path. Preserve official quoted/source evidence and captured bytes rather than rewriting them as normative instructions.
