// Executed inside the real ClassWorkspaceView by CombatMathUiSmoke (test builds only).
(async () => {
    const checks = [];
    const assert = (condition, name) => { if (!condition) throw Error(name); checks.push(name); };
    try {
        const models = ui.workspace.formulaCatalog.models;
        assert(models.length === 26, 'All 26 models loaded');
        assert(katex.version === '0.19.1', 'Pinned KaTeX 0.19.1');
        let blocks = 0;
        for (const model of models) {
            const rendered = ZiapMath.render(model);
            assert(rendered.dataset.math === (model.mathBlocks?.length ? 'rendered' : 'fallback'), 'Render ' + model.id);
            if (model.mathBlocks?.length) {
                blocks += model.mathBlocks.length;
                assert(rendered.querySelectorAll('.katex-display').length === model.mathBlocks.length, 'All blocks: ' + model.id);
                assert(rendered.querySelectorAll('math').length === model.mathBlocks.length, 'Accessible MathML: ' + model.id);
                for (const entry of [...model.variables, ...model.coefficients, ...model.constants]) {
                    const notation = ZiapMath.symbol(entry.latex, entry.symbol);
                    assert(entry.latex ? notation.querySelector('.katex') : notation.className === 'formula-label' && notation.textContent === entry.symbol && !notation.querySelector('.katex'), 'Notation/label: ' + model.id + '/' + entry.symbol);
                }
            }
        }
        const plain = 'Original <img src=x onerror=alert(1)> is text';
        for (const source of [null, '', '\\frac{', '\\unsupported{x}', '\\href{https://example.com}{X}',
            '\\includegraphics{https://example.com/x}', '\\htmlClass{evil}{x}', '\\htmlStyle{color:red}{x}',
            '\\url{https://example.com}', '\\def\\a{a}\\a', '\\gdef\\a{a}', '\\newcommand{\\a}{a}',
            'x'.repeat(4097), '{'.repeat(33) + 'x' + '}'.repeat(33), '\\begin{matrix}x\\end{matrix}',
            '<script>alert(1)</script>', '\\rule{999999em}{999999em}']) {
            const rendered = ZiapMath.render({ expression: plain, mathBlocks: [{ label: 'Invalid', latex: source }] });
            assert(rendered.dataset.math === 'fallback' && rendered.textContent === plain && !rendered.querySelector('img,script'), 'Safe fallback: ' + String(source).slice(0, 60));
        }
        for (const mathBlocks of [null, [], {}, [null], Array(17).fill({ label: '', latex: 'x' }), [{ label: 5, latex: 'x' }]]) {
            const rendered = ZiapMath.render({ expression: plain, mathBlocks });
            assert(rendered.dataset.math === 'fallback' && rendered.textContent === plain, 'Legacy/malformed fallback');
        }
        const mixed = ZiapMath.render({ expression: plain, mathBlocks: [{ label: 'Good', latex: 'x' }, { label: 'Bad', latex: '\\unsupported' }] });
        assert(mixed.textContent === plain && !mixed.querySelector('.katex'), 'Invalid block preserves full original expression');
        assert(ZiapMath.render(models.find(m => m.id === 'b2')).dataset.math === 'rendered', 'Errors do not affect next formula');
        const formats = ZiapMath.render({ expression: 'fallback', mathBlocks: [{ label: 'Formats', latex: '\\begin{aligned}x_i^2&=\\sum_{j=1}^n\\frac{j}{n}\\\\y&=\\max\\left(\\left\\lfloor x\\right\\rfloor,\\operatorname{round}(x)\\right)\\end{aligned}' }] });
        assert(formats.dataset.math === 'rendered', 'Fractions sums indices exponents sized delimiters floor round multiline');
        // Test both clipboard paths without changing the app permissions.
        const clipboardDescriptor = Object.getOwnPropertyDescriptor(navigator, 'clipboard');
        try {
            let copied;
            Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText: async value => { copied = value; } } });
            const formula = ZiapMath.render(models.find(m => m.id === 'whisper'));
            formula.querySelector('button').click(); await Promise.resolve();
            assert(copied === models.find(m => m.id === 'whisper').mathBlocks[0].latex, 'Copy exact LaTeX source');
            Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText: async () => { throw Error('denied'); } } });
            formula.querySelector('button').click(); await new Promise(resolve => setTimeout(resolve, 0));
            assert(formula.querySelector('textarea').value === copied, 'Clipboard denied: selectable source');
        } finally {
            if (clipboardDescriptor) Object.defineProperty(navigator, 'clipboard', clipboardDescriptor);
            else delete navigator.clipboard;
        }
        const m = id => models.find(model => model.id === id);
        // Structural semantic checks; no contract expression is evaluated.
        assert(m('b2').mathBlocks[1].latex.startsWith('D=\\operatorname{round}\\left(\\max'), 'B2 minimum precedes rounding');
        assert(m('dot.tick').mathBlocks[0].latex.includes('\\begin{cases}'), 'B2 and non-B2 are alternative branches');
        assert(m('whisper').mathBlocks[0].latex.includes('\\Delta\\mathrm{PS}') && m('whisper').exceptions.some(e => e.includes('MDR')), 'W2 records actual HP, no second MDR');
        assert(m('conversion.cv1').mathBlocks.some(b => b.latex.includes('h\\cdot q_') && b.latex.includes('\\sum_i q_i,N')), 'CV1 HP weight and capped paid quota sum');
        assert(m('conversion.cv1').mathBlocks[0].latex.includes('\\left\\lfloor') && m('conversion.cv1').mathBlocks[1].latex.includes('\\Delta\\mathrm{PT}'), 'CV1 integer dues and effective payment shares');
        assert(m('conversion.cv1').conditions.some(c => c.includes('ramo non si paga e la sua quota resta zero')), 'CV1 inactive resource branches keep zero payment shares');
        assert(models.flatMap(m => m.uses).some(u => u.balance === 'In attesa del primo bilanciamento') && !models.flatMap(m => m.uses).some(u => u.balance === 'Non bilanciato (segnaposto)'), 'Implemented Ressaw awaits first balance');
        assert(m('heal.lifesteal').mathBlocks[0].latex.includes('\\right\\rfloor+f'), 'Lifesteal flat amount after floor');
        assert(m('sacrifice.abyss').mathBlocks[0].latex.includes('\\mathrm{PS}-1'), 'Abyss preserves one HP');
        assert(m('critical').mathBlocks[1].latex.includes('k_{\\mathrm{ecc}}'), 'Critical overflow coefficient stays symbolic');
        assert(m('puntozero').mathBlocks[0].latex.includes('R\\cdot(1-i)'), 'Punto Zero ignores only the defense share');
        window.mathTestReport = { passed: true, checks: checks.length, models: models.length, blocks, details: checks };
    } catch (error) { window.mathTestReport = { passed: false, error: String(error), checks }; }
})();
