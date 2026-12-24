/**
 * RhythmCode (Püskül) - Python Academy Task Controller (Tasks 1-10)
 * Orchestrates PathForkEngine across Fill, Debug, Parsons, and Predict modes.
 */
(function () {
    const FAILURE_MESSAGES = {
        outOfBounds: 'Püskül yol sınırının dışına çıktı! Adım sayısını veya yönü kontrol et.',
        noStar: 'Bu adımda yıldız yok! yildiz_topla() yalnızca yıldız olan adımda çalışır.',
        missingStars: 'Bayrağa ulaştın ama yolda toplanmamış yıldızlar kaldı!',
        notAtGoal: 'Püskül henüz hedefe ulaşamadı. Kodu gözden geçirip tekrar dene.',
        earlyFork: 'Püskül henüz yol ayrımına ulaşmadı! Önce düz gitmelisin.',
        invalidBranch: 'Bu kavşakta o yöne giden bir yol yok!',
        alreadyForked: 'Püskül zaten bir yola girdi! İkinci kez sapamaz.',
        wrongBranch: 'Püskül yanlış yola saptı! Hedef bayrağın bulunduğu yolu kontrol et.',
        wrongPrediction: 'Tahminin tutmadı! Kodu adım adım izleyip doğru yolu tekrar seç.',
        maxSteps: 'Kod çok uzun sürdü (güvenlik sınırı). Döngü sayısını kontrol et.'
    };

    class PythonAcademyController {
        constructor(taskId) {
            this.taskId = parseInt(taskId, 10);
            this.level = window.PythonAcademyLevels ? window.PythonAcademyLevels[this.taskId] : null;
            this.isCompleted = false;
            this.toastTimer = null;
            this.startedAt = Date.now();
            this._videoPausedMs = 0;
            const initialVideoModal = document.getElementById('lessonVideoModal');
            this._videoPausedAt = (initialVideoModal && !initialVideoModal.classList.contains('d-none'))
                ? this.startedAt
                : 0;

            if (!this.level) {
                console.warn(`PythonAcademyLevels[${this.taskId}] not found.`);
                return;
            }

            this.scene = this.level.scene || 'pathfork';
            this.mode = this.level.mode || 'fill'; // fill | debug | parsons | predict
            this.glossaryLockedOff = !!this.level.glossaryLockedOff;
            this.defaultGlossary = typeof this.level.defaultGlossary === 'boolean'
                ? this.level.defaultGlossary
                : !this.glossaryLockedOff;

            this.workspaceRoot = document.getElementById('pyAcademyWorkspace');
            this.editorDrawer = document.getElementById('pyEditorDrawer');
            this.statusEl = document.getElementById('pyTaskStatus');
            this.runBtn = document.getElementById('pyRunBtn');
            this.drawerRunBtn = document.getElementById('pyDrawerRunBtn');
            this.stopBtn = document.getElementById('pyStopBtn');
            this.undoBtn = document.getElementById('pyUndoBtn');
            this.clearBtn = document.getElementById('pyClearBtn');
            this.glossaryBtn = document.getElementById('pyGlossaryBtn');
            this.openDrawerBtn = document.getElementById('pyOpenDrawerBtn');
            this.closeDrawerBtn = document.getElementById('pyCloseDrawerBtn');
            this.drawerBackdrop = document.getElementById('pyDrawerBackdrop');
            this.slotCountBadge = document.getElementById('pySlotCountPill');
            this.stageBadge = document.getElementById('pyStageBadge');
            this.stageStepper = document.getElementById('pyStageStepper');
            this.stageTransitionBanner = document.getElementById('pyStageTransitionBanner');
            this.codeEditorArea = document.getElementById('pyCodeEditorArea');
            this.openCountBadge = document.getElementById('pyOpenCountBadge');
            this.canvasEl = document.getElementById('pyGridCanvas');
            this.miniSceneEl = document.getElementById('pyMiniSceneArea');

            this.stages = Array.isArray(this.level.stages) && this.level.stages.length > 0
                ? this.level.stages
                : [{
                    lines: this.level.lines,
                    parsonsLines: this.level.parsonsLines,
                    bank: this.level.bank,
                    initialValues: this.level.initialValues,
                    solution: this.level.solution,
                    target: null
                }];
            this.stageIndex = 0;

            this._initWorld();
            this._initEditor();

            this.runner = new PythonAstRunner(this.world, {
                onLineActive: (lineIdx, badge, tone) => this.editor.setActiveLine(lineIdx, badge, tone)
            });

            this._configureModeUI();
            this._bindEvents();
            this._syncBadges();
            this._showInitialStatus();

            if (window.PuskulGuide && this.taskId === 1) {
                this.guide = new window.PuskulGuide(this);
                const replayBtn = document.getElementById('pyGuideReplayBtn');
                if (replayBtn) {
                    replayBtn.addEventListener('click', () => this.guide.start(true));
                }
                this.guide.maybeAutoStart();
            }
        }

        _showInitialStatus() {
            if (!this.statusEl) return;
            this.statusEl.textContent = '';
            this.statusEl.classList.add('d-none');
            this.statusEl.classList.remove('is-toast-visible');
        }

        _bindPredictMode() {
            if (this.mode === 'predict' && typeof this.world.enablePredictMode === 'function') {
                this.world.enablePredictMode((sel) => {
                    this._updateStatus(`Tahminin: ${sel.label} — Şimdi ▶ Kontrol Et butonuna bas!`, 'info');
                });
            }
        }

        _initWorld() {
            if (this.canvasEl) this.canvasEl.classList.add('d-none');
            if (this.miniSceneEl) this.miniSceneEl.classList.remove('d-none');
            this.world = new PathForkEngine('pyMiniSceneArea');
            this.world.taskId = this.taskId;
            this.world.loadLevel(this.level, 0);
            this._bindPredictMode();
            this.stageSnapshot = this.world.getSnapshot();
        }

        _initEditor() {
            const editorConfig = {
                codeId: 'pyCodeEditorArea',
                bankId: 'pyTokenBankArea',
                level: this.stages[0],
                taskId: this.taskId,
                glossaryLockedOff: this.glossaryLockedOff,
                defaultGlossary: this.defaultGlossary,
                onChange: () => this._syncBadges()
            };

            if (this.mode === 'parsons' && window.PythonParsonsEditor) {
                this.editor = new PythonParsonsEditor(editorConfig);
            } else {
                this.editor = new PythonSlotEditor(editorConfig);
            }
        }

        _configureModeUI() {
            if (this.glossaryBtn && this.glossaryLockedOff) {
                this.glossaryBtn.classList.add('d-none');
            }
            if (this.mode === 'predict') {
                if (this.runBtn) this.runBtn.textContent = '🔮 Kontrol Et';
                if (this.drawerRunBtn) this.drawerRunBtn.textContent = '🔮 Kontrol Et';
                if (this.undoBtn) this.undoBtn.classList.add('d-none');
                if (this.clearBtn) this.clearBtn.classList.add('d-none');
                const bankWrap = document.querySelector('.py-bank-wrap');
                if (bankWrap) bankWrap.classList.add('d-none');
            }
        }

        _bindEvents() {
            if (this.runBtn) this.runBtn.addEventListener('click', () => this.runProgram());
            if (this.drawerRunBtn) this.drawerRunBtn.addEventListener('click', () => this.runProgram());
            if (this.stopBtn) this.stopBtn.addEventListener('click', () => this.stopProgram());
            if (this.openDrawerBtn) this.openDrawerBtn.addEventListener('click', () => this._setDrawerOpen(true));
            if (this.closeDrawerBtn) this.closeDrawerBtn.addEventListener('click', () => this._setDrawerOpen(false));
            if (this.drawerBackdrop) this.drawerBackdrop.addEventListener('click', () => this._setDrawerOpen(false));

            if (this.undoBtn) {
                this.undoBtn.addEventListener('click', () => {
                    if (this.editor.undo()) {
                        if (this.mode === 'predict') this._configureModeUI();
                        this._updateStatus('Son değişiklik geri alındı.');
                    }
                });
            }

            if (this.clearBtn) {
                this.clearBtn.addEventListener('click', () => {
                    this.stopProgram();
                    this.editor.clear();
                    if (this.mode === 'predict') {
                        if (typeof this.world.clearPrediction === 'function') {
                            this.world.clearPrediction();
                            this._bindPredictMode();
                        }
                        this._configureModeUI();
                    }
                    this.world.restoreSnapshot(this.stageSnapshot);
                    this._updateStatus('Temizlendi. Tekrar deneyebilirsin.');
                });
            }

            if (this.glossaryBtn && !this.glossaryLockedOff) {
                const syncGlossaryBtn = (active) => {
                    this.glossaryBtn.classList.toggle('is-active', active);
                    this.glossaryBtn.setAttribute('aria-pressed', active ? 'true' : 'false');
                };
                syncGlossaryBtn(this.editor.showGlossary);
                this.glossaryBtn.addEventListener('click', () => {
                    const active = this.editor.toggleGlossary();
                    if (this.mode === 'predict') this._configureModeUI();
                    syncGlossaryBtn(active);
                    if (active && window.StudentTelemetry) {
                        const elapsedSec = this._consumeTaskElapsedSeconds();
                        window.StudentTelemetry.sendEvent(this.taskId, 'hint', elapsedSec);
                    }
                });
            }

            const retryBtn = document.getElementById('celebrationRetryBtn');
            if (retryBtn) retryBtn.addEventListener('click', () => window.location.reload());

            const nextNavBtn = document.getElementById('pyNextNavBtn');
            if (nextNavBtn && window.AcademyProgress) {
                const nextId = parseInt(nextNavBtn.dataset.nextId || '0', 10);
                const syncNext = () => {
                    if (!nextId) return;
                    const unlocked = window.AcademyProgress.isTaskUnlocked(nextId);
                    nextNavBtn.classList.toggle('is-nav-locked', !unlocked);
                    nextNavBtn.setAttribute('aria-disabled', unlocked ? 'false' : 'true');
                    nextNavBtn.title = unlocked ? 'Sonraki Göreve Geç' : 'Önce bu görevi tamamla!';
                };
                syncNext();
                nextNavBtn.addEventListener('click', (e) => {
                    if (nextId && !window.AcademyProgress.isTaskUnlocked(nextId)) {
                        e.preventDefault();
                        if (window.RhythmMixer) window.RhythmMixer.playErrorSoft();
                    }
                });
                this._syncNextNav = syncNext;
            }

            this._onKeyDown = (e) => {
                if (window.PythonAcademyUI) window.PythonAcademyUI.handleKeyDown(this, e);
            };
            document.addEventListener('keydown', this._onKeyDown);

            this._onViewportResize = () => {
                if (typeof window !== 'undefined' && window.innerWidth > 991.98 && this.workspaceRoot?.classList.contains('is-drawer-open')) {
                    this._setDrawerOpen(false);
                }
            };
            this._onPageHide = () => this.destroy();
            this._onRuntimeError = () => {
                this._setRunningUI(false);
                this._updateStatus('Beklenmeyen bir tarayıcı hatası oluştu. Sayfayı yenileyip tekrar deneyebilirsin.', 'error');
            };
            this._onVideoOpened = () => {
                if (!this._videoPausedAt) this._videoPausedAt = Date.now();
            };
            this._onVideoClosed = () => {
                if (this._videoPausedAt) {
                    this._videoPausedMs += Math.max(0, Date.now() - this._videoPausedAt);
                    this._videoPausedAt = 0;
                }
            };
            window.addEventListener('puskul:video-opened', this._onVideoOpened);
            window.addEventListener('puskul:video-closed', this._onVideoClosed);
            window.addEventListener('resize', this._onViewportResize);
            window.addEventListener('pagehide', this._onPageHide);
            window.addEventListener('error', this._onRuntimeError);
        }

        _setDrawerOpen(open) {
            if (window.PythonAcademyUI) window.PythonAcademyUI.setDrawerOpen(this, open);
        }

        _syncBadges() {
            const filled = this.editor.getFilledCount();
            const total = this.editor.getTotalSlots();
            if (this.undoBtn) this.undoBtn.disabled = !this.editor.canUndo();
            if (this.slotCountBadge) {
                if (this.mode === 'predict') {
                    this.slotCountBadge.textContent = '🔮 Tahmin';
                    this.slotCountBadge.classList.add('is-complete');
                } else {
                    this.slotCountBadge.textContent = `${filled} / ${total} Boşluk`;
                    this.slotCountBadge.classList.toggle('is-complete', filled === total);
                }
            }
            if (this.openCountBadge) {
                this.openCountBadge.textContent = this.mode === 'predict' ? '🔮' : `${filled}/${total}`;
            }
            if (this.stageBadge) {
                if (this.stages.length > 1) {
                    this.stageBadge.textContent = `Soru ${this.stageIndex + 1} / ${this.stages.length}`;
                    this.stageBadge.classList.remove('d-none');
                } else {
                    this.stageBadge.classList.add('d-none');
                }
            }
            this._renderStageStepper();
        }

        _renderStageStepper(completedThrough = this.stageIndex - 1) {
            if (window.PythonAcademyUI) window.PythonAcademyUI.renderStageStepper(this, completedThrough);
        }

        _updateStatus(msg, tone = 'neutral', showToast = true) {
            if (window.PythonAcademyUI) window.PythonAcademyUI.updateStatus(this, msg, tone, showToast);
        }

        _setRunningUI(running) {
            if (this.runBtn) this.runBtn.disabled = running;
            if (this.drawerRunBtn) this.drawerRunBtn.disabled = running;
            if (this.stopBtn) {
                this.stopBtn.disabled = !running;
                this.stopBtn.classList.toggle('d-none', !running);
            }
        }

        _consumeTaskElapsedSeconds() {
            const now = Date.now();
            const activeVideoMs = this._videoPausedAt ? Math.max(0, now - this._videoPausedAt) : 0;
            const taskMs = Math.max(0, (now - this.startedAt) - this._videoPausedMs - activeVideoMs);
            this.startedAt = now;
            this._videoPausedMs = 0;
            if (this._videoPausedAt) this._videoPausedAt = now;
            return Math.max(1, Math.round(taskMs / 1000));
        }

        stopProgram() {
            this.runner.stop();
            this._setRunningUI(false);
            if (this._stageTransitionTimer) {
                clearTimeout(this._stageTransitionTimer);
                this._stageTransitionTimer = null;
            }
            if (typeof this._stageTransitionResolve === 'function') {
                this._stageTransitionResolve(true);
                this._stageTransitionResolve = null;
            }
            if (this.stageTransitionBanner) {
                this.stageTransitionBanner.classList.add('d-none');
            }
            if (this.stageSnapshot) {
                this.world.restoreSnapshot(this.stageSnapshot);
            } else if (typeof this.world.reset === 'function') {
                this.world.reset(false);
            }
            this._updateStatus('Durduruldu. Tekrar deneyebilirsin.');
        }

        async runProgram(options = {}) {
            const isDemo = !!options.isDemo;

            if (this.mode === 'predict') {
                const pred = typeof this.world.getPrediction === 'function' ? this.world.getPrediction() : null;
                if (!pred && !isDemo) {
                    if (window.RhythmMixer) window.RhythmMixer.playErrorSoft();
                    this._updateStatus('Önce Püskül\'ün gideceği yolu seç!', 'error');
                    this._setDrawerOpen(false);
                    return null;
                }
            } else if (this.editor.hasEmptySlots()) {
                if (!isDemo) {
                    if (window.RhythmMixer) window.RhythmMixer.playErrorSoft();
                    this._updateStatus('Önce tüm renkli boşlukları doldur!', 'error');
                    this._setDrawerOpen(true);
                }
                return null;
            }

            this._setDrawerOpen(false);
            if (window.RhythmMixer) window.RhythmMixer.ensureContext();
            this._setRunningUI(true);
            if (this.stageSnapshot) {
                this.world.restoreSnapshot(this.stageSnapshot);
            } else {
                this.world.loadLevel(this.level, 0);
            }
            this._updateStatus(isDemo ? '🎬 Püskül demoyu çalıştırıyor...' : 'Python kodu satır satır çalışıyor...', 'info');

            const isLastStage = this.stageIndex >= this.stages.length - 1;
            const runOpts = {};

            if (this.mode === 'predict') {
                const pred = this.world.getPrediction();
                runOpts.predictCheck = (w) => {
                    if (typeof w.matchesPrediction === 'function' && w.matchesPrediction(pred)) {
                        return { status: isLastStage ? 'won' : 'stage_won' };
                    }
                    return { status: 'failed', reason: 'wrongPrediction' };
                };
            }

            const codeLines = this.editor.buildCodeLines();
            let result;
            try {
                result = await this.runner.run(codeLines, runOpts);
            } catch (err) {
                console.error('PythonAstRunner error:', err);
                this._setRunningUI(false);
                if (!isDemo) {
                    this._updateStatus('Kod çalıştırılırken beklenmeyen bir hata oluştu, tekrar dene.', 'error');
                }
                return null;
            }
            this._setRunningUI(false);

            if (isDemo) {
                if (result.status === 'won' || result.status === 'stage_won') {
                    this._updateStatus('🎬 Püskül doğru yola ulaştı! Şimdi sıra sende!', 'success');
                }
                return result;
            }

            if (result.status === 'stopped') return result;

            const effectiveStatus = (result.status === 'won' && !isLastStage) ? 'stage_won' : result.status;

            if (effectiveStatus === 'stage_won') {
                if (this.world && typeof this.world.notifyWin === 'function') {
                    this.world.notifyWin();
                }
                if (window.RhythmMixer) window.RhythmMixer.playPop(760);

                const completedIdx = this.stageIndex;
                const nextNum = completedIdx + 2;
                const totalNum = this.stages.length;
                this._renderStageStepper(completedIdx);
                this._setRunningUI(true);

                const stageElapsedSec = this._consumeTaskElapsedSeconds();
                if (window.StudentTelemetry) {
                    window.StudentTelemetry.sendEvent(this.taskId, 'attempt', stageElapsedSec);
                }

                if (this.stageTransitionBanner) {
                    this.stageTransitionBanner.textContent = `✅ Soru ${completedIdx + 1} Doğru! → Soru ${nextNum} / ${totalNum} geliyor...`;
                    this.stageTransitionBanner.classList.remove('d-none');
                }

                const cancelled = await new Promise((resolve) => {
                    this._stageTransitionResolve = resolve;
                    this._stageTransitionTimer = setTimeout(() => {
                        this._stageTransitionTimer = null;
                        this._stageTransitionResolve = null;
                        resolve(false);
                    }, 1250);
                });

                if (cancelled || this._isDestroyed) {
                    this._setRunningUI(false);
                    return { ...result, status: 'stopped' };
                }

                if (this.stageTransitionBanner) {
                    this.stageTransitionBanner.classList.add('d-none');
                }

                this.stageIndex++;
                this.world.loadLevel(this.level, this.stageIndex);
                this._bindPredictMode();
                this.stageSnapshot = this.world.getSnapshot();
                const nextStage = this.stages[this.stageIndex];
                this.editor.loadStage(nextStage, this.taskId * 100 + this.stageIndex);
                this._configureModeUI();
                this._syncBadges();
                this._setRunningUI(false);

                if (this.codeEditorArea) {
                    this.codeEditorArea.classList.remove('is-stage-entering');
                    void this.codeEditorArea.offsetWidth;
                    this.codeEditorArea.classList.add('is-stage-entering');
                }
                this._updateStatus(`Soru ${this.stageIndex + 1} / ${this.stages.length} hazır — doğru yolu seç!`, 'info');
                return { ...result, status: 'stage_won' };
            }

            const elapsedSec = this._consumeTaskElapsedSeconds();

            if (effectiveStatus === 'syntax_error') {
                this._updateStatus(result.message, 'error');
                if (window.RhythmMixer) window.RhythmMixer.playErrorSoft();
                if (window.StudentTelemetry) window.StudentTelemetry.sendEvent(this.taskId, 'syntax_error', elapsedSec);
                return;
            }

            if (effectiveStatus !== 'won') {
                const msg = result.reason === 'wrongPrediction'
                    ? this._buildWrongPredictionFeedback()
                    : (FAILURE_MESSAGES[result.reason] || 'Henüz olmadı, tekrar dene!');
                this._updateStatus(msg, 'error');
                if (window.RhythmMixer) window.RhythmMixer.playErrorSoft();
                if (window.StudentTelemetry) window.StudentTelemetry.sendEvent(this.taskId, 'logic_error', elapsedSec);
                if (this.stageSnapshot && this.world && typeof this.world.restoreSnapshot === 'function') {
                    this.world.restoreSnapshot(this.stageSnapshot);
                }
                if (this.mode === 'predict' && this.world && typeof this.world.clearPrediction === 'function') {
                    this.world.clearPrediction();
                }
                return;
            }

            const telemetryPromise = window.StudentTelemetry
                ? window.StudentTelemetry.sendEvent(this.taskId, 'complete', elapsedSec)
                : Promise.resolve(null);
            await this._triggerComplete(telemetryPromise);
        }

        _buildWrongPredictionFeedback() {
            const stage = this.stages[this.stageIndex];
            const doors = stage?.variant?.doors;
            const predicted = this.world?.predictedBranch;
            const expected = stage?.expectedBranch;
            if (Array.isArray(doors) && doors.length > 0 && predicted && expected) {
                const predDoor = doors.find((d) => d.id === predicted);
                const expDoor = doors.find((d) => d.id === expected);
                if (predDoor && expDoor) {
                    if (predDoor.step !== expDoor.step && predDoor.side === expDoor.side) {
                        return 'Yönün doğru ama adım sayısı farklı! for döngüsünün kaç kez tekrar ettiğini tekrar say.';
                    }
                    if (predDoor.step === expDoor.step && predDoor.side !== expDoor.side) {
                        return 'Adım sayın doğru ama yön farklı! if / elif / else koşulunun sonucunu tekrar kontrol et.';
                    }
                }
            }
            return FAILURE_MESSAGES.wrongPrediction;
        }

        async _triggerComplete(telemetryPromise = null) {
            if (this.isCompleted) return;
            this.isCompleted = true;

            if (this.world && typeof this.world.notifyWin === 'function') {
                this.world.notifyWin();
            }
            if (window.AcademyProgress) window.AcademyProgress.completeTask(this.taskId);

            const pending = [];
            if (telemetryPromise) pending.push(telemetryPromise);
            if (typeof fetch === 'function') {
                pending.push(
                    fetch('/api/academy/complete', {
                        method: 'POST',
                        credentials: 'same-origin',
                        headers: { 'Content-Type': 'application/json' },
                        body: JSON.stringify({ taskId: this.taskId })
                    }).catch(() => null)
                );
            }

            if (pending.length > 0) {
                await Promise.race([
                    Promise.allSettled(pending),
                    new Promise((resolve) => setTimeout(resolve, 2500))
                ]);
            }

            if (typeof this._syncNextNav === 'function') this._syncNextNav();
            if (window.RhythmMixer && typeof window.RhythmMixer.playSuccess === 'function') {
                window.RhythmMixer.playSuccess();
            }

            this._updateStatus('Harika! Python kodun kusursuz çalıştı!', 'success');
            if (window.PythonAcademyUI) window.PythonAcademyUI.showCelebrationModal(this);
        }

        destroy() {
            this._isDestroyed = true;
            if (this._stageTransitionTimer) {
                clearTimeout(this._stageTransitionTimer);
                this._stageTransitionTimer = null;
            }
            if (typeof this._stageTransitionResolve === 'function') {
                this._stageTransitionResolve(true);
                this._stageTransitionResolve = null;
            }
            if (this._onKeyDown && typeof document !== 'undefined') {
                document.removeEventListener('keydown', this._onKeyDown);
                this._onKeyDown = null;
            }
            if (this._onViewportResize && typeof window !== 'undefined') {
                window.removeEventListener('resize', this._onViewportResize);
                this._onViewportResize = null;
            }
            if (this._onPageHide && typeof window !== 'undefined') {
                window.removeEventListener('pagehide', this._onPageHide);
                this._onPageHide = null;
            }
            if (this._onVideoOpened && typeof window !== 'undefined') {
                window.removeEventListener('puskul:video-opened', this._onVideoOpened);
                this._onVideoOpened = null;
            }
            if (this._onVideoClosed && typeof window !== 'undefined') {
                window.removeEventListener('puskul:video-closed', this._onVideoClosed);
                this._onVideoClosed = null;
            }
            if (this._onRuntimeError && typeof window !== 'undefined') {
                window.removeEventListener('error', this._onRuntimeError);
                this._onRuntimeError = null;
            }
            if (this.runner) this.runner.stop();
            if (this.world && typeof this.world.destroy === 'function') this.world.destroy();
        }
    }

    window.PythonAcademyController = PythonAcademyController;

    document.addEventListener('DOMContentLoaded', () => {
        const root = document.getElementById('pyAcademyWorkspace');
        if (!root) return;
        const taskId = parseInt(root.dataset.taskId || '0', 10);
        if (Number.isInteger(taskId) && taskId >= 1 && taskId <= 10) {
            window.currentPythonController = new PythonAcademyController(taskId);
        }
    });
})();
