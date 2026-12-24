/**
 * RhythmCode (Püskül) - Safe Line-by-Line Python Subset AST Parser & Runner (Zero eval)
 * Supports if/elif/else, simple arithmetic comparisons, not, yildiz_var(), for..in range(N),
 * and path-fork actions (sola_git(), saga_git(), duz_git(), yildiz_topla()).
 */
(function () {
    const SENSOR_MAP = {
        'yildiz_var()': 'starHere'
    };

    const SIMPLE_ACTIONS = new Set([
        'sola_git()',
        'saga_git()',
        'duz_git()',
        'yildiz_topla()'
    ]);

    function checkForbiddenSyntax(rawText) {
        const text = String(rawText || '');
        if (/\b(and|or)\b/.test(text)) {
            return 'and/or bağlaçları bu sınavda yasaktır!';
        }
        if (/(\+=|-=|\*=|\/=|:=)/.test(text) || /(?<![=!<>])=(?!=)/.test(text)) {
            return 'Değişken atama (=) bu sınavda yasaktır!';
        }
        return null;
    }

    function parseAction(text) {
        if (SIMPLE_ACTIONS.has(text)) {
            return { action: text, arg: null };
        }
        return null;
    }

    function parseArithExpr(raw) {
        const text = raw.trim();
        if (/^-?\d+$/.test(text)) {
            return { kind: 'num', value: parseInt(text, 10) };
        }
        const binMatch = /^(\d+)\s*([+\-*])\s*(\d+)$/.exec(text);
        if (binMatch) {
            const left = parseInt(binMatch[1], 10);
            const op = binMatch[2];
            const right = parseInt(binMatch[3], 10);
            const value = op === '+' ? left + right : (op === '-' ? left - right : left * right);
            return { kind: 'num', value };
        }
        return null;
    }

    function parseBooleanAtom(raw) {
        const text = raw.trim();
        if (!text) return null;

        if (text === 'True') return { kind: 'bool', value: true };
        if (text === 'False') return { kind: 'bool', value: false };

        if (text.startsWith('not ')) {
            const inner = parseBooleanAtom(text.slice(4));
            if (inner) return { kind: 'not', operand: inner };
            return null;
        }

        if (SENSOR_MAP[text]) {
            return { kind: 'sensor', sensor: SENSOR_MAP[text] };
        }

        const cmpMatch = /^(.+?)\s*(==|!=|>=|<=|>|<)\s*(.+)$/.exec(text);
        if (cmpMatch) {
            const left = parseArithExpr(cmpMatch[1]);
            const right = parseArithExpr(cmpMatch[3]);
            if (left && right) {
                return { kind: 'compare', left: left.value, op: cmpMatch[2], right: right.value };
            }
        }

        return null;
    }

    function parseBooleanCondition(rawCond) {
        const text = String(rawCond || '').trim();
        if (!text) return null;
        if (checkForbiddenSyntax(text)) return null;
        return parseBooleanAtom(text);
    }

    function parsePythonLines(lines) {
        let pos = 0;

        function parseBlock(expectedIndent) {
            const stmts = [];
            while (pos < lines.length) {
                const line = lines[pos];
                if (!line.text) {
                    pos++;
                    continue;
                }
                if (line.indent < expectedIndent) break;
                if (line.indent > expectedIndent) {
                    return { error: `Satır ${line.lineIndex + 1} girintisi hatalı!` };
                }

                const text = line.text;

                const forbiddenErr = checkForbiddenSyntax(text);
                if (forbiddenErr) {
                    return { error: `Satır ${line.lineIndex + 1}: ${forbiddenErr}` };
                }

                const act = parseAction(text);
                if (act) {
                    stmts.push({ type: 'action', action: act.action, arg: act.arg, lineIndex: line.lineIndex });
                    pos++;
                    continue;
                }

                const forMatch = /^for\s+([a-zA-Z_]\w*)\s+in\s+range\(\s*(\d+)\s*\)\s*:$/.exec(text);
                if (forMatch) {
                    const loopVar = forMatch[1];
                    const count = parseInt(forMatch[2], 10);
                    const lineIndex = line.lineIndex;
                    pos++;
                    const bodyRes = parseBlock(expectedIndent + 1);
                    if (bodyRes.error) return bodyRes;
                    if (!bodyRes.stmts.length) {
                        return { error: `Satır ${lineIndex + 1} döngü içi boş olamaz!` };
                    }
                    stmts.push({ type: 'for', loopVar, count, body: bodyRes.stmts, lineIndex });
                    continue;
                }

                const ifMatch = /^if\s+(.+)\s*:$/.exec(text);
                if (ifMatch) {
                    const firstCond = parseBooleanCondition(ifMatch[1]);
                    if (!firstCond) {
                        return { error: `Satır ${line.lineIndex + 1}: Geçersiz koşul '${ifMatch[1].trim()}'!` };
                    }
                    const branches = [];
                    const firstLine = line.lineIndex;
                    pos++;
                    const thenRes = parseBlock(expectedIndent + 1);
                    if (thenRes.error) return thenRes;
                    if (!thenRes.stmts.length) {
                        return { error: `Satır ${firstLine + 1} if bloğu içi boş olamaz!` };
                    }
                    branches.push({ cond: firstCond, body: thenRes.stmts, lineIndex: firstLine });

                    while (pos < lines.length && lines[pos].indent === expectedIndent) {
                        const elifMatch = /^else\s+if\s+(.+)\s*:$/.exec(lines[pos].text);
                        if (!elifMatch) break;
                        const elifForbidden = checkForbiddenSyntax(lines[pos].text);
                        if (elifForbidden) {
                            return { error: `Satır ${lines[pos].lineIndex + 1}: ${elifForbidden}` };
                        }
                        const elifCond = parseBooleanCondition(elifMatch[1]);
                        if (!elifCond) {
                            return { error: `Satır ${lines[pos].lineIndex + 1}: Geçersiz koşul '${elifMatch[1].trim()}'!` };
                        }
                        const elifLine = lines[pos].lineIndex;
                        pos++;
                        const elifRes = parseBlock(expectedIndent + 1);
                        if (elifRes.error) return elifRes;
                        if (!elifRes.stmts.length) {
                            return { error: `Satır ${elifLine + 1} else if bloğu içi boş olamaz!` };
                        }
                        branches.push({ cond: elifCond, body: elifRes.stmts, lineIndex: elifLine });
                    }

                    let elseBody = null;
                    let elseLine = null;
                    if (pos < lines.length && lines[pos].indent === expectedIndent && /^else\s*:$/.test(lines[pos].text)) {
                        elseLine = lines[pos].lineIndex;
                        pos++;
                        const elseRes = parseBlock(expectedIndent + 1);
                        if (elseRes.error) return elseRes;
                        if (!elseRes.stmts.length) {
                            return { error: `Satır ${elseLine + 1} else bloğu içi boş olamaz!` };
                        }
                        elseBody = elseRes.stmts;
                    }

                    stmts.push({ type: 'ifChain', branches, elseBody, elseLine, lineIndex: firstLine });
                    continue;
                }

                return {
                    error: `Satır ${line.lineIndex + 1} geçersiz kod! Renkli boşluklara uygun parçayı yerleştir.`
                };
            }
            return { stmts };
        }

        const result = parseBlock(0);
        if (result.error) return result;
        if (pos < lines.length) {
            return { error: `Satır ${lines[pos].lineIndex + 1} beklenmeyen ifade!` };
        }
        return { ast: result.stmts };
    }

    class PythonAstRunner {
        constructor(world, options = {}) {
            this.world = world;
            this.onLineActive = options.onLineActive || (() => {});
            this.stepDelayMs = options.stepDelayMs || 380;
            this.maxSteps = options.maxSteps || 200;
            this.isRunning = false;
            this.runToken = 0;
        }

        stop() {
            this.runToken++;
            this.isRunning = false;
            this.onLineActive(null, '');
        }

        _wait(ms, token) {
            return new Promise((resolve) => {
                setTimeout(() => resolve(token === this.runToken), ms);
            });
        }

        _evalCondition(node) {
            if (node.kind === 'bool') return node.value;
            if (node.kind === 'sensor') {
                return !!(typeof this.world.evaluateSensor === 'function'
                    ? this.world.evaluateSensor(node.sensor)
                    : this.world.sense(node.sensor));
            }
            if (node.kind === 'compare') {
                switch (node.op) {
                    case '==': return node.left === node.right;
                    case '!=': return node.left !== node.right;
                    case '>': return node.left > node.right;
                    case '<': return node.left < node.right;
                    case '>=': return node.left >= node.right;
                    case '<=': return node.left <= node.right;
                    default: return false;
                }
            }
            if (node.kind === 'not') {
                return !this._evalCondition(node.operand);
            }
            return false;
        }

        _execAction(stmt) {
            if (typeof this.world.executeAction === 'function') {
                return this.world.executeAction(stmt.action, stmt.arg);
            }
            return { ok: false, reason: 'unknownAction' };
        }

        async run(codeLines, opts = {}) {
            const parsed = parsePythonLines(codeLines);
            if (parsed.error) {
                return { status: 'syntax_error', message: parsed.error };
            }

            const token = ++this.runToken;
            this.isRunning = true;
            const delay = opts.instant ? 0 : this.stepDelayMs;
            let steps = 0;

            const execList = async (stmts) => {
                for (const stmt of stmts) {
                    if (token !== this.runToken) return { status: 'stopped' };
                    if (++steps > this.maxSteps) return { status: 'failed', reason: 'maxSteps' };

                    if (stmt.type === 'action') {
                        this.onLineActive(stmt.lineIndex, '▶', 'info');
                        const res = this._execAction(stmt) || { ok: true };
                        if (!res.ok) {
                            return { status: 'failed', reason: res.reason };
                        }
                        if (delay > 0) {
                            const cont = await this._wait(delay, token);
                            if (!cont) return { status: 'stopped' };
                        }
                    } else if (stmt.type === 'for') {
                        const count = Math.max(0, Math.min(50, stmt.count));
                        for (let i = 0; i < count; i++) {
                            if (token !== this.runToken) return { status: 'stopped' };
                            this.onLineActive(stmt.lineIndex, `Tur ${i + 1}/${count}`, 'loop');
                            if (delay > 0) {
                                const cont = await this._wait(Math.round(delay * 0.55), token);
                                if (!cont) return { status: 'stopped' };
                            }
                            const sub = await execList(stmt.body);
                            if (sub.status !== 'ok') return sub;
                        }
                    } else if (stmt.type === 'ifChain') {
                        let matched = false;
                        for (const br of stmt.branches) {
                            if (token !== this.runToken) return { status: 'stopped' };
                            const condVal = this._evalCondition(br.cond);
                            this.onLineActive(br.lineIndex, condVal ? 'True ✓' : 'False ✗', condVal ? 'true' : 'false');
                            if (delay > 0) {
                                const cont = await this._wait(Math.round(delay * 0.6), token);
                                if (!cont) return { status: 'stopped' };
                            }
                            if (condVal) {
                                matched = true;
                                const sub = await execList(br.body);
                                if (sub.status !== 'ok') return sub;
                                break;
                            }
                        }
                        if (!matched && stmt.elseBody) {
                            this.onLineActive(stmt.elseLine, 'else ✓', 'true');
                            if (delay > 0) {
                                const cont = await this._wait(Math.round(delay * 0.5), token);
                                if (!cont) return { status: 'stopped' };
                            }
                            const sub = await execList(stmt.elseBody);
                            if (sub.status !== 'ok') return sub;
                        }
                    }
                }
                return { status: 'ok' };
            };

            const finalRes = await execList(parsed.ast);
            this.isRunning = false;
            this.onLineActive(null, '');

            if (finalRes.status !== 'ok') return finalRes;

            if (opts.predictCheck && typeof opts.predictCheck === 'function') {
                return opts.predictCheck(this.world);
            }

            if (typeof this.world.isWon === 'function' && this.world.isWon()) {
                return { status: 'won' };
            }
            if (typeof this.world.getFailureReason === 'function') {
                return { status: 'failed', reason: this.world.getFailureReason() };
            }
            return { status: 'failed', reason: 'notAtGoal' };
        }
    }

    if (typeof window !== 'undefined') {
        window.PythonAstRunner = PythonAstRunner;
        window.parsePythonLines = parsePythonLines;
        window.parseBooleanCondition = parseBooleanCondition;
    }
    if (typeof module !== 'undefined' && module.exports) {
        module.exports = { PythonAstRunner, parsePythonLines, parseBooleanCondition };
    }
})();
