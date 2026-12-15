/* Shared presentation only. Contract text is never evaluated or interpolated as HTML. */
(() => {
    'use strict';
    const commands = new Set(('frac dfrac tfrac sum prod min max operatorname mathrm mathit mathbf text left right ' +
        'lfloor rfloor lceil rceil begin end cases aligned gathered cdot times div le ge lt gt neq in ' +
        'quad qquad mid bmod mod overline underbrace underset substack limits ' +
        'alpha beta gamma delta epsilon theta lambda mu pi rho sigma tau phi omega Delta Sigma ' +
        'lvert rvert langle rangle to mapsto infty').split(' '));
    const limits = Object.freeze({ length: 4096, depth: 32, blocks: 16, maxExpand: 200, maxSize: 20 });
    function validate(source) {
        if (typeof source !== 'string' || !source.trim() || source.length > limits.length || /[\x00-\x08\x0b-\x1f<>]|(?:https?:|data:|javascript:|\/\/)/i.test(source)) throw Error('Unsupported source');
        for (const match of source.matchAll(/\\([a-zA-Z]+|.)/g)) {
            if (!commands.has(match[1]) && !/^[\\,;:! {}_%|]$/.test(match[1])) throw Error('Unsupported command');
        }
        for (const match of source.matchAll(/\\(?:begin|end)\s*\{([^}]+)\}/g)) {
            if (!['aligned', 'gathered', 'cases'].includes(match[1])) throw Error('Unsupported environment');
        }
        let depth = 0;
        for (const c of source.replace(/\\[{}]/g, '')) {
            if (c === '{' && ++depth > limits.depth) throw Error('Expression too deep');
            if (c === '}' && --depth < 0) throw Error('Unbalanced expression');
        }
        if (depth !== 0) throw Error('Unbalanced expression');
        return source;
    }
    function typeset(target, source, displayMode) {
        validate(source);
        // Fresh macros per call: no definitions or state can leak to other formulas.
        globalThis.katex.render(source, target, {
            displayMode, throwOnError: true, trust: false, strict: 'error',
            maxExpand: limits.maxExpand, maxSize: limits.maxSize,
            output: 'htmlAndMathml', macros: Object.create(null), globalGroup: false,
        });
    }
    const node = (tag, cls, text) => {
        const element = document.createElement(tag);
        if (cls) element.className = cls;
        if (text !== undefined) element.textContent = text;
        return element;
    };
    function symbol(source, plain) {
        if (typeof source !== 'string' || !source.trim()) return node('span', 'formula-label', plain);
        const span = node('span', 'math-symbol');
        try { typeset(span, source, false); }
        catch { span.textContent = plain; }
        return span;
    }
    function render(model) {
        const container = node('div', 'math-formula');
        const fallback = () => {
            container.replaceChildren(node('pre', 'expression math-fallback', model.expression || ''));
            container.dataset.math = 'fallback';
            return container;
        };
        const blocks = model.mathBlocks;
        if (!Array.isArray(blocks) || !blocks.length || blocks.length > limits.blocks) return fallback();
        try {
            for (const block of blocks) {
                if (!block || typeof block.label !== 'string' || block.label.length > 200) return fallback();
                const figure = node('figure', 'math-block');
                const caption = node('figcaption', 'math-caption', block.label);
                const copy = node('button', 'math-copy', 'Copia LaTeX');
                copy.type = 'button';
                copy.setAttribute('aria-label', 'Copia LaTeX: ' + block.label);
                copy.addEventListener('click', async () => {
                    try {
                        await navigator.clipboard.writeText(block.latex);
                        copy.textContent = 'Copiato';
                    } catch {
                        let input = figure.querySelector('textarea');
                        if (!input) {
                            input = node('textarea', 'math-source');
                            input.readOnly = true; input.value = block.latex;
                            input.setAttribute('aria-label', 'Sorgente LaTeX');
                            figure.append(input);
                        }
                        input.focus(); input.select(); copy.textContent = 'Ctrl+C per copiare';
                    }
                });
                caption.append(copy);
                const scroll = node('div', 'math-scroll');
                scroll.tabIndex = 0;
                scroll.setAttribute('role', 'group');
                scroll.setAttribute('aria-label', block.label);
                const equation = node('div', 'math-equation');
                typeset(equation, block.latex, true);
                scroll.append(equation); figure.append(caption, scroll); container.append(figure);
            }
            container.dataset.math = 'rendered';
        } catch { return fallback(); }
        return container;
    }
    globalThis.ZiapMath = Object.freeze({ render, symbol, validate, limits });
})();
