(function () {
    const lineIf = (cond, indent = 0) => ({ indent, parts: [{ text: 'if ', kind: 'kw' }, { text: cond, kind: 'cond' }, { text: ':', kind: 'punct' }] });
    const lineElseIf = (cond, indent = 0) => ({ indent, parts: [{ text: 'else if ', kind: 'kw' }, { text: cond, kind: 'cond' }, { text: ':', kind: 'punct' }] });
    const lineElse = (indent = 0) => ({ indent, parts: [{ text: 'else', kind: 'kw-else' }, { text: ':', kind: 'punct' }] });
    const lineAct = (act, indent = 1) => ({ indent, parts: [{ text: act, kind: 'action' }] });

    const forkStage = (branches, expectedBranch, lines) => ({
        variant: { stepsBeforeFork: 0, branches, doors: [], goalStep: 0, goalBranch: expectedBranch, expectedStep: 0, stars: [] },
        expectedBranch,
        lines,
        bank: [],
        solution: {}
    });

    // V1 ve V2 için ortak 6 soru (her bölümde 1 soru; >, <, ==, !=, >=, <= operatörleri eşit — ikişer kez)
    const PYTHON_CH1_LEVELS = {
        // Görev 1: Sadece if — tek koşul (Doğru / Yanlış seçimi, ==) -> left
        1: {
            scene: 'pathfork',
            mode: 'predict',
            defaultGlossary: false,
            stages: [
                {
                    variant: {
                        stepsBeforeFork: 0,
                        branches: ['left', 'right'],
                        doors: [],
                        goalStep: 0,
                        goalBranch: 'left',
                        expectedStep: 0,
                        stars: [],
                        choiceLabels: {
                            left: { icon: '✅', label: 'Doğru (Çalışır)' },
                            right: { icon: '❌', label: 'Yanlış (Çalışmaz)' }
                        }
                    },
                    expectedBranch: 'left',
                    lines: [
                        lineIf('6 == 6'),
                        lineAct('sola_git()')
                    ],
                    bank: [],
                    solution: {}
                }
            ]
        },

        // Görev 2: if / else (>) -> right
        2: {
            scene: 'pathfork',
            mode: 'predict',
            defaultGlossary: false,
            stages: [
                forkStage(['left', 'right'], 'right', [
                    lineIf('2 > 5'),
                    lineAct('sola_git()'),
                    lineElse(),
                    lineAct('saga_git()')
                ])
            ]
        },

        // Görev 3: if / else if / else (!=, >=) -> straight
        3: {
            scene: 'pathfork',
            mode: 'predict',
            defaultGlossary: false,
            stages: [
                forkStage(['left', 'straight', 'right'], 'straight', [
                    lineIf('7 != 7'),
                    lineAct('sola_git()'),
                    lineElseIf('8 >= 8'),
                    lineAct('duz_git()'),
                    lineElse(),
                    lineAct('saga_git()')
                ])
            ]
        },

        // Görev 4: İç İçe if (<=, >) -> straight
        4: {
            scene: 'pathfork',
            mode: 'predict',
            defaultGlossary: false,
            stages: [
                forkStage(['left', 'straight', 'right'], 'straight', [
                    lineIf('9 <= 12'),
                    lineIf('3 > 8', 1),
                    lineAct('sola_git()', 2),
                    lineElse(1),
                    lineAct('duz_git()', 2),
                    lineElse(),
                    lineAct('saga_git()')
                ])
            ]
        },

        // Görev 5: Karma Değerlendirme I (==, <, <) -> right
        5: {
            scene: 'pathfork',
            mode: 'predict',
            defaultGlossary: false,
            glossaryLockedOff: true,
            stages: [
                forkStage(['left', 'straight', 'right'], 'right', [
                    lineIf('2 + 3 == 6'),
                    lineAct('sola_git()'),
                    lineElseIf('9 < 4'),
                    lineAct('duz_git()'),
                    lineElseIf('2 < 1'),
                    lineAct('sola_git()'),
                    lineElse(),
                    lineAct('saga_git()')
                ])
            ]
        },

        // Görev 6: Karma Değerlendirme II · Final (>=, !=, <=) -> left
        6: {
            scene: 'pathfork',
            mode: 'predict',
            defaultGlossary: false,
            glossaryLockedOff: true,
            stages: [
                forkStage(['left', 'straight', 'right'], 'left', [
                    lineIf('10 >= 6'),
                    lineIf('5 != 3', 1),
                    lineAct('sola_git()', 2),
                    lineElseIf('7 <= 7', 1),
                    lineAct('duz_git()', 2),
                    lineElse(1),
                    lineAct('saga_git()', 2),
                    lineElse(),
                    lineAct('saga_git()')
                ])
            ]
        }
    };

    if (typeof window !== 'undefined') {
        window.PYTHON_CH1_LEVELS = PYTHON_CH1_LEVELS;
        window.PythonAcademyLevels = Object.assign(window.PythonAcademyLevels || {}, PYTHON_CH1_LEVELS);
    }
    if (typeof module !== 'undefined' && module.exports) {
        module.exports = { PYTHON_CH1_LEVELS };
    }
})();
