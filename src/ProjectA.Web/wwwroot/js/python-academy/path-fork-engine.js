/**
 * Püskül Python Akademi - Simple Path-Fork World Engine (SRP)
 * Coordinate-free path-fork stage: straight step stones (0..N) leading to
 * Left / Straight / Right branch choices, optional stars, and Predict mode.
 * Works both in Browser (DOM + SVG) and Headless Node.js (containerId = null).
 */
(function () {
    const SVG_NS = 'http://www.w3.org/2000/svg';
    const BRANCH_META = {
        left: { label: 'Sol Yol', icon: '⬅️' },
        straight: { label: 'Düz Yol', icon: '⬆️' },
        right: { label: 'Sağ Yol', icon: '➡️' }
    };

    function createSvgEl(tag, attrs = {}, text = null) {
        const el = document.createElementNS(SVG_NS, tag);
        for (const [k, v] of Object.entries(attrs)) el.setAttribute(k, String(v));
        if (text !== null) el.textContent = text;
        return el;
    }

    function createDomEl(tag, className, text = null) {
        const el = document.createElement(tag);
        if (className) el.className = className;
        if (text !== null) el.textContent = text;
        return el;
    }

    class PathForkEngine {
        constructor(containerId = null) {
            this.container = (containerId && typeof document !== 'undefined')
                ? document.getElementById(containerId)
                : null;
            this.level = null;
            this.stageIndex = 0;
            this.stepsBeforeFork = 0;
            this.branches = [];
            this.doors = [];
            this.goalStep = 0;
            this.goalBranch = null;
            this.expectedStep = null;
            this.stars = new Set();
            this.step = 0;
            this.chosenBranch = null;
            this.collectedStars = new Set();
            this.predictMode = false;
            this.predictedBranch = null;
            this.onPredictSelect = null;
            this.taskId = 1;
            this._rootEl = null;
            this._hudEl = null;
            this._stageBoxEl = null;
            this._loveWrapEl = null;
            this._svgWrapEl = null;
            this._branchesEl = null;
            this._loveBridge = null;
            this._loveReady = false;
            this.render('init');
        }

        _resolveVariant(levelConfig, stageIndex) {
            if (!levelConfig) return {};
            const st = Array.isArray(levelConfig.stages) ? levelConfig.stages[stageIndex] : null;
            if (st && st.variant) return st.variant;
            if (Array.isArray(levelConfig.variants)) return levelConfig.variants[stageIndex] || levelConfig.variants[0] || {};
            return levelConfig;
        }

        loadLevel(levelConfig, stageIndex = 0) {
            this.level = levelConfig;
            this.stageIndex = stageIndex;
            const stage = (levelConfig && Array.isArray(levelConfig.stages)) ? levelConfig.stages[stageIndex] : null;
            const v = this._resolveVariant(levelConfig, stageIndex);

            this.stepsBeforeFork = Number.isInteger(v.stepsBeforeFork) ? Math.max(0, v.stepsBeforeFork) : 0;
            this.branches = Array.isArray(v.branches) ? v.branches.slice() : [];
            this.doors = Array.isArray(v.doors) ? v.doors.map((d) => ({ id: d.id, step: d.step, side: d.side })) : [];
            this.goalStep = v.goalStep !== undefined ? v.goalStep : this.stepsBeforeFork;
            this.goalBranch = v.goalBranch !== undefined ? v.goalBranch : null;
            this.expectedStep = v.expectedStep !== undefined
                ? v.expectedStep
                : (stage && stage.expectedStep !== undefined ? stage.expectedStep : (v.goalStep !== undefined ? v.goalStep : null));
            this.stars = new Set(Array.isArray(v.stars) ? v.stars : []);
            this.choiceLabels = (v.choiceLabels && typeof v.choiceLabels === 'object') ? v.choiceLabels : null;
            this.noMoveBranch = v.noMoveBranch || null;

            this.step = 0;
            this.chosenBranch = null;
            this.collectedStars = new Set();
            this.predictedBranch = null;
            this.predictMode = false;
            this.onPredictSelect = null;
            this.taskId = (levelConfig && Number.isInteger(levelConfig.taskId)) ? levelConfig.taskId : this.taskId;
            this.render('load');
        }

        reset() {
            if (this.level) this.loadLevel(this.level, this.stageIndex);
        }

        getSnapshot() {
            return {
                step: this.step,
                chosenBranch: this.chosenBranch,
                collectedStars: Array.from(this.collectedStars)
            };
        }

        restoreSnapshot(snap) {
            if (!snap) return;
            this.step = Number.isInteger(snap.step) ? snap.step : 0;
            this.chosenBranch = snap.chosenBranch !== undefined ? snap.chosenBranch : null;
            this.collectedStars = new Set(Array.isArray(snap.collectedStars) ? snap.collectedStars : []);
            this.render('reset');
        }

        notifyWin() {
            this._syncLove('win');
        }

        evaluateSensor(sensorName) {
            return sensorName === 'starHere' && this.stars.has(this.step) && !this.collectedStars.has(this.step);
        }

        _playSound(kind) {
            const mixer = typeof window !== 'undefined' ? window.RhythmMixer : null;
            if (!mixer) return;
            if (kind === 'err') mixer.playErrorSoft();
            else if (kind === 'step') mixer.playNote('Do', 0.14, 'triangle', 0.22);
            else if (kind === 'star') mixer.playPop(660);
            else mixer.playPop(540);
        }

        executeAction(actionName) {
            if (actionName === 'duz_git()') {
                if (this.chosenBranch !== null) {
                    this._playSound('err');
                    this._syncLove('error');
                    return { ok: false, reason: 'alreadyForked' };
                }
                if (this.step < this.stepsBeforeFork) {
                    this.step += 1;
                    this._playSound('step');
                    this.render('step');
                    return { ok: true };
                }
                if (this.step === this.stepsBeforeFork && this.branches.includes('straight')) {
                    this.chosenBranch = 'straight';
                    this._playSound('fork');
                    this.render('fork');
                    return { ok: true };
                }
                this._playSound('err');
                this.render('error');
                return { ok: false, reason: 'outOfBounds' };
            }

            if (actionName === 'sola_git()' || actionName === 'saga_git()') {
                const side = actionName === 'sola_git()' ? 'left' : 'right';
                if (this.chosenBranch !== null) { this._playSound('err'); this._syncLove('error'); return { ok: false, reason: 'alreadyForked' }; }

                if (this.doors.length > 0) {
                    const door = this.doors.find((d) => d.step === this.step && d.side === side);
                    if (!door) {
                        this._playSound('err');
                        this._syncLove('error');
                        return { ok: false, reason: this.step === 0 ? 'earlyFork' : 'invalidBranch' };
                    }
                    this.chosenBranch = door.id;
                    this._playSound('fork');
                    this.render('fork');
                    return { ok: true };
                }

                if (this.step < this.stepsBeforeFork) { this._playSound('err'); this._syncLove('error'); return { ok: false, reason: 'earlyFork' }; }
                if (!this.branches.includes(side)) { this._playSound('err'); this._syncLove('error'); return { ok: false, reason: 'invalidBranch' }; }
                this.chosenBranch = side;
                this._playSound('fork');
                this.render('fork');
                return { ok: true };
            }

            if (actionName === 'yildiz_topla()') {
                if (this.stars.has(this.step) && !this.collectedStars.has(this.step)) {
                    this.collectedStars.add(this.step);
                    this._playSound('star');
                    this.render('star');
                    return { ok: true };
                }
                this._playSound('err');
                this._syncLove('error');
                return { ok: false, reason: 'noStar' };
            }

            return { ok: false, reason: 'unknownAction' };
        }

        isWon() {
            return this.step === this.goalStep
                && this.chosenBranch === this.goalBranch
                && this.collectedStars.size >= this.stars.size;
        }

        getFailureReason() {
            if (this.collectedStars.size < this.stars.size) return 'missingStars';
            if (this.goalBranch !== null && this.chosenBranch !== null && this.chosenBranch !== this.goalBranch) {
                return 'wrongBranch';
            }
            return 'notAtGoal';
        }

        enablePredictMode(onSelect) {
            this.predictMode = true;
            this.predictedBranch = null;
            this.onPredictSelect = typeof onSelect === 'function' ? onSelect : null;
            this.render();
        }

        getPrediction() {
            return this.predictedBranch ? { branch: this.predictedBranch } : null;
        }

        clearPrediction() {
            this.predictedBranch = null;
            this.render();
        }

        selectPrediction(branch) {
            this._selectPrediction(branch);
        }

        matchesPrediction(pred) {
            const effectiveBranch = this.chosenBranch ?? this.noMoveBranch;
            return !!pred
                && effectiveBranch === pred.branch
                && (this.expectedStep == null || this.step === this.expectedStep)
                && this.collectedStars.size >= this.stars.size;
        }

        _isValidChoice(choice) {
            if (this.doors.length > 0) {
                return this.doors.some((d) => d.id === choice);
            }
            return this.branches.includes(choice);
        }

        _selectPrediction(branch) {
            if (!this.predictMode || !this._isValidChoice(branch)) return;
            this.predictedBranch = branch;
            this._playSound('fork');
            this.render('predict');
            if (this.onPredictSelect) {
                const isDoor = this.doors.some((d) => d.id === branch);
                const custom = this.choiceLabels && this.choiceLabels[branch];
                const label = isDoor ? `${branch} Kapısı` : (custom ? custom.label : (BRANCH_META[branch] ? BRANCH_META[branch].label : branch));
                this.onPredictSelect({ branch, label });
            }
        }

        _computeGeometry() {
            const centerH = 180;
            const hasDoors = this.doors.length > 0;
            const forkV = hasDoors ? 36 : (this.branches.length > 0 ? 110 : 54);
            const startV = hasDoors ? 216 : 206;
            const total = Math.max(0, this.stepsBeforeFork);
            const stonePoints = [];
            for (let i = 0; i <= total; i++) {
                const ratio = total === 0 ? 1 : i / total;
                stonePoints.push({ step: i, h: centerH, v: startV - ratio * (startV - forkV) });
            }
            const branchTargets = { left: { h: 72, v: 46 }, straight: { h: centerH, v: 38 }, right: { h: 288, v: 46 } };
            const doorTargets = {};
            this.doors.forEach((d) => {
                const stPt = stonePoints[Math.min(d.step, stonePoints.length - 1)] || { h: centerH, v: forkV };
                doorTargets[d.id] = { h: d.side === 'left' ? 76 : 284, v: stPt.v, step: d.step, side: d.side };
            });
            return {
                width: 360, height: 256, viewTop: -12, centerH, forkV, startV, stonePoints,
                branchTargets, doorTargets
            };
        }

        _renderSvgScene() {
            const g = this._computeGeometry();
            const svg = createSvgEl('svg', { viewBox: `0 ${g.viewTop} ${g.width} ${g.height}`, class: 'py-pathfork-svg', role: 'img', 'aria-label': 'Yol ayrımı sahnesi' });
            const drawRoad = (h1, v1, h2, v2, outer, inner, dashed) => {
                svg.appendChild(createSvgEl('line', { x1: h1, y1: v1, x2: h2, y2: v2, stroke: outer, 'stroke-width': 20, 'stroke-linecap': 'round' }));
                const attrs = { x1: h1, y1: v1, x2: h2, y2: v2, stroke: inner, 'stroke-width': 4, 'stroke-linecap': 'round' };
                if (dashed) attrs['stroke-dasharray'] = '6 6';
                svg.appendChild(createSvgEl('line', attrs));
            };

            drawRoad(g.centerH, g.startV, g.centerH, g.forkV, '#DDD7EA', '#6A3A9A', true);

            if (this.doors.length > 0) {
                this.doors.forEach((door) => {
                    const end = g.doorTargets[door.id];
                    const stPt = g.stonePoints[Math.min(door.step, g.stonePoints.length - 1)];
                    if (!end || !stPt) return;
                    const isChosen = this.chosenBranch === door.id;
                    const isPred = this.predictMode && this.predictedBranch === door.id;
                    drawRoad(stPt.h, stPt.v, end.h, end.v,
                        isChosen ? '#A7F3D0' : (isPred ? '#FBCFE8' : '#DDD7EA'),
                        isChosen ? '#0F9D76' : (isPred ? '#FF1A7A' : '#8B5BC0'), false);
                });
            } else {
                this.branches.forEach((branch) => {
                    const end = g.branchTargets[branch];
                    if (!end) return;
                    const isChosen = this.chosenBranch === branch;
                    const isPred = this.predictMode && this.predictedBranch === branch;
                    drawRoad(g.centerH, g.forkV, end.h, end.v,
                        isChosen ? '#A7F3D0' : (isPred ? '#FBCFE8' : '#DDD7EA'),
                        isChosen ? '#0F9D76' : (isPred ? '#FF1A7A' : '#8B5BC0'), false);
                });
            }

            g.stonePoints.forEach((pt) => {
                const isFork = pt.step === this.stepsBeforeFork;
                svg.appendChild(createSvgEl('circle', {
                    cx: pt.h, cy: pt.v, r: isFork ? 13 : 10,
                    fill: pt.step <= this.step ? '#EDE9FE' : '#FFFFFF',
                    stroke: isFork ? '#6A3A9A' : '#8B5BC0', 'stroke-width': isFork ? 3 : 2
                }));
                if (pt.step > 0) {
                    svg.appendChild(createSvgEl('text', { x: pt.h - 22, y: pt.v + 4, 'text-anchor': 'end', 'font-size': '11', 'font-weight': '800', fill: '#4A3B5C' }, String(pt.step)));
                }
                if (this.stars.has(pt.step)) {
                    const done = this.collectedStars.has(pt.step);
                    svg.appendChild(createSvgEl('text', { x: pt.h + 22, y: pt.v + 5, 'text-anchor': 'start', 'font-size': done ? '13' : '16', fill: done ? '#0F9D76' : '#D97706' }, done ? '✓' : '⭐'));
                }
            });

            if (this.doors.length > 0) {
                this.doors.forEach((door) => {
                    const end = g.doorTargets[door.id];
                    if (!end) return;
                    const isChosen = this.chosenBranch === door.id;
                    const isPred = this.predictMode && this.predictedBranch === door.id;
                    svg.appendChild(createSvgEl('circle', {
                        cx: end.h, cy: end.v, r: 19,
                        fill: isChosen ? '#ECFDF5' : (isPred ? '#FFF1F5' : '#FFFFFF'),
                        stroke: isChosen ? '#0F9D76' : (isPred ? '#FF1A7A' : '#6A3A9A'), 'stroke-width': 3
                    }));
                    svg.appendChild(createSvgEl('text', { x: end.h, y: end.v + 6, 'text-anchor': 'middle', 'font-size': '15', 'font-weight': '900', fill: isPred ? '#FF1A7A' : '#241A32' },
                        door.id));
                });
            } else {
                this.branches.forEach((branch) => {
                    const end = g.branchTargets[branch];
                    if (!end) return;
                    const isGoal = !this.predictMode && this.goalBranch === branch;
                    const isPred = this.predictMode && this.predictedBranch === branch;
                    svg.appendChild(createSvgEl('circle', {
                        cx: end.h, cy: end.v, r: 20,
                        fill: isGoal ? '#ECFDF5' : (isPred ? '#FFF1F5' : '#FFFFFF'),
                        stroke: isGoal ? '#0F9D76' : (isPred ? '#FF1A7A' : '#6A3A9A'), 'stroke-width': 3
                    }));
                    svg.appendChild(createSvgEl('text', { x: end.h, y: end.v + 5, 'text-anchor': 'middle', 'font-size': '15', 'font-weight': '800', fill: '#241A32' },
                        isGoal ? '🏁' : (isPred ? '🔮' : BRANCH_META[branch].icon)));
                    svg.appendChild(createSvgEl('text', { x: end.h, y: end.v - 25, 'text-anchor': 'middle', 'font-size': '12', 'font-weight': '800', fill: '#241A32' },
                        BRANCH_META[branch].label));
                });
            }

            if (this.doors.length === 0 && this.branches.length === 0 && !this.predictMode && this.goalStep > 0) {
                const goalPt = g.stonePoints[Math.min(this.goalStep, g.stonePoints.length - 1)];
                if (goalPt) svg.appendChild(createSvgEl('text', { x: goalPt.h, y: goalPt.v - 20, 'text-anchor': 'middle', 'font-size': '18' }, '🏁'));
            }

            let pPt = g.stonePoints[Math.min(this.step, g.stonePoints.length - 1)] || { h: g.centerH, v: g.startV };
            if (this.chosenBranch) {
                if (g.doorTargets[this.chosenBranch]) pPt = g.doorTargets[this.chosenBranch];
                else if (g.branchTargets[this.chosenBranch]) pPt = g.branchTargets[this.chosenBranch];
            }
            svg.appendChild(createSvgEl('circle', { cx: pPt.h, cy: pPt.v, r: 15, fill: '#241A32' }));
            svg.appendChild(createSvgEl('circle', { cx: pPt.h, cy: pPt.v, r: 12, fill: '#6A3A9A' }));
            svg.appendChild(createSvgEl('circle', { cx: pPt.h - 4, cy: pPt.v - 2, r: 2.3, fill: '#FFFFFF' }));
            svg.appendChild(createSvgEl('circle', { cx: pPt.h + 4, cy: pPt.v - 2, r: 2.3, fill: '#FFFFFF' }));
            return svg;
        }

        _buildBridgeState() {
            return {
                taskId: this.taskId,
                stepsBeforeFork: this.stepsBeforeFork,
                branches: this.branches,
                doors: this.doors,
                goalStep: this.goalStep,
                goalBranch: this.goalBranch,
                stars: Array.from(this.stars),
                step: this.step,
                chosenBranch: this.chosenBranch,
                collectedStars: Array.from(this.collectedStars),
                predictMode: this.predictMode,
                predictedBranch: this.predictedBranch
            };
        }

        _syncLove(eventName = 'sync') {
            if (this._loveBridge && !this._loveBridge.hasFailed) {
                this._loveBridge.pushState(this._buildBridgeState(), eventName);
            }
        }

        _ensureDomShell() {
            if (this._rootEl) return;
            this.container.textContent = '';

            this._rootEl = createDomEl('div', 'py-pathfork-scene');
            this._hudEl = createDomEl('div', 'py-pathfork-hud');
            this._stageBoxEl = createDomEl('div', 'py-pathfork-stage-box');
            this._loveWrapEl = createDomEl('div', 'py-love-stage-wrap');
            this._svgWrapEl = createDomEl('div', 'py-pathfork-svg-wrap');
            this._branchesEl = createDomEl('div', 'py-pathfork-branches');

            this._stageBoxEl.appendChild(this._loveWrapEl);
            this._stageBoxEl.appendChild(this._svgWrapEl);
            this._rootEl.appendChild(this._hudEl);
            this._rootEl.appendChild(this._stageBoxEl);
            this._rootEl.appendChild(this._branchesEl);
            this.container.appendChild(this._rootEl);

            if (typeof window !== 'undefined' && typeof window.LoveStageBridge === 'function') {
                this._loveBridge = new window.LoveStageBridge({
                    onReady: () => {
                        this._loveReady = true;
                        if (this._stageBoxEl) this._stageBoxEl.classList.add('is-love-ready');
                        this._syncLove('load');
                    },
                    onPredict: (branch) => {
                        this._selectPrediction(branch);
                    },
                    onError: () => {
                        this._loveReady = false;
                        if (this._stageBoxEl) this._stageBoxEl.classList.remove('is-love-ready');
                        this.render('fallback');
                    }
                });
                const mounted = this._loveBridge.mount(this._loveWrapEl);
                if (!mounted) {
                    this._loveBridge = null;
                }
            }
        }

        render(eventName = 'sync') {
            if (!this.container || typeof document === 'undefined') return;
            this._ensureDomShell();

            this._hudEl.textContent = '';
            let hudCount = 0;
            if (this.stepsBeforeFork > 0) {
                this._hudEl.appendChild(createDomEl('span', 'py-pathfork-pill', `Adım: ${this.step} / ${this.stepsBeforeFork}`));
                hudCount += 1;
            }
            if (this.stars.size > 0) {
                this._hudEl.appendChild(createDomEl('span', 'py-pathfork-pill', `⭐ ${this.collectedStars.size} / ${this.stars.size}`));
                hudCount += 1;
            }
            this._hudEl.style.display = hudCount > 0 ? '' : 'none';

            if (!this._loveReady) {
                this._svgWrapEl.textContent = '';
                this._svgWrapEl.appendChild(this._renderSvgScene());
            }

            this._branchesEl.textContent = '';
            if (this.predictMode && this.doors.length > 0) {
                this._branchesEl.style.display = '';
                this._branchesEl.className = 'py-pathfork-branches py-door-grid';
                this.doors.forEach((door) => {
                    const isPred = this.predictedBranch === door.id;
                    const isChosen = this.chosenBranch === door.id;
                    const btn = createDomEl('button', `py-pathfork-branch-btn py-door-btn${isPred ? ' is-predicted' : ''}${isChosen ? ' is-chosen' : ''}`, `🚪 ${door.id}`);
                    btn.type = 'button';
                    btn.dataset.branch = door.id;
                    btn.setAttribute('aria-pressed', isPred ? 'true' : 'false');
                    btn.addEventListener('click', () => this._selectPrediction(door.id));
                    this._branchesEl.appendChild(btn);
                });
            } else if (this.predictMode && this.branches.length > 0) {
                this._branchesEl.style.display = '';
                this._branchesEl.className = 'py-pathfork-branches';
                this.branches.forEach((branch) => {
                    const custom = this.choiceLabels && this.choiceLabels[branch];
                    const meta = custom || BRANCH_META[branch] || { label: branch, icon: '⬆️' };
                    const isPred = this.predictedBranch === branch;
                    const isChosen = this.chosenBranch === branch;
                    const btn = createDomEl('button', `py-pathfork-branch-btn${isPred ? ' is-predicted' : ''}${isChosen ? ' is-chosen' : ''}`, `${meta.icon} ${meta.label}`);
                    btn.type = 'button';
                    btn.dataset.branch = branch;
                    btn.setAttribute('aria-pressed', isPred ? 'true' : 'false');
                    btn.addEventListener('click', () => this._selectPrediction(branch));
                    this._branchesEl.appendChild(btn);
                });
            } else {
                this._branchesEl.style.display = 'none';
            }

            this._syncLove(eventName);
        }

        destroy() {
            if (this._loveBridge) {
                this._loveBridge.destroy();
                this._loveBridge = null;
            }
            this._loveReady = false;
            this._rootEl = null;
            if (this.container) this.container.textContent = '';
        }
    }

    if (typeof window !== 'undefined') window.PathForkEngine = PathForkEngine;
    if (typeof module !== 'undefined' && module.exports) module.exports = { PathForkEngine };
})();
