# Formula renderer

KaTeX **0.19.1**, pinned from the official npm package (`katex-0.19.1.tgz`).
Upstream: https://github.com/KaTeX/KaTeX/releases/tag/v0.19.1
The unmodified distributable JS, CSS and all fonts are local. MIT license in
`katex-0.19.1/LICENSE` applies to the package and its fonts. No CDN or runtime download.

Load `katex.min.css`, `formula-renderer.css`, `katex.min.js`, then
`formula-renderer.js` from the local mapped origin. `ZiapMath.render(model)` returns
a DOM node; `ZiapMath.symbol(latex, plain)` renders inline notation for tables.
No Fusion formulas live in this component. Mathematical expressions are typeset,
never evaluated. Main blocks use display mode and accessible MathML.

Optional `mathBlocks: [{label, latex}]`; optional `latex` on variables, coefficients
and constants. `expression` remains mandatory and is displayed in full if any block
is malformed, unsupported, or rejected. No partial equation hides the fallback.
Only mathematical symbols declare `latex`; ordinary labels (duration, radius,
window, etc.) omit it and use the normal UI font, without KaTeX. Branch conditions,
including inactive CV1 resource branches, remain in natural language.
Each call has fresh macros, `trust:false`, `strict:'error'`, `throwOnError:true`,
`maxExpand:200`, `maxSize:20`. Source: at most 4096 characters, 32 brace levels,
16 blocks per model. The command/environment allowlist excludes macro definitions,
HTML extensions, resource references, links and layout primitives with arbitrary size.
The host retains its CSP and denies external resources, permissions and navigation.

Equations scroll horizontally at narrow widths and inherit theme colors. Copy uses
the clipboard API; if denied, a selected read-only source field enables Ctrl+C.
