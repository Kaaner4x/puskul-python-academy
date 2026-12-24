/**
 * RhythmCode (Püskül) - Python Academy UI Helpers
 * Handles mobile drawer toggling, stage stepper rendering, status toasts,
 * celebration modal display, and Predict-mode keyboard shortcuts.
 */
(function () {
    const PythonAcademyUI = {
        setDrawerOpen(ctrl, open) {
            if (!ctrl.workspaceRoot) return;
            const isMobileDrawer = typeof window !== 'undefined' && window.innerWidth <= 991.98;
            const shouldLockStage = open && isMobileDrawer;
            ctrl.workspaceRoot.classList.toggle('is-drawer-open', shouldLockStage);
            if (ctrl.editorDrawer) {
                ctrl.editorDrawer.classList.toggle('is-open', shouldLockStage);
            }
            if (ctrl.openDrawerBtn) {
                ctrl.openDrawerBtn.setAttribute('aria-expanded', shouldLockStage ? 'true' : 'false');
            }
            const stagePanel = ctrl.workspaceRoot.querySelector('.py-stage-panel');
            if (stagePanel) {
                if (shouldLockStage) {
                    stagePanel.setAttribute('aria-hidden', 'true');
                    stagePanel.inert = true;
                } else {
                    stagePanel.removeAttribute('aria-hidden');
                    stagePanel.inert = false;
                }
            }
        },

        renderStageStepper(ctrl, completedThrough) {
            if (!ctrl.stageStepper) return;
            if (ctrl.stages.length <= 1) {
                ctrl.stageStepper.classList.add('d-none');
                return;
            }
            ctrl.stageStepper.classList.remove('d-none');
            ctrl.stageStepper.textContent = '';

            const label = document.createElement('span');
            label.className = 'py-stage-stepper-label';
            label.textContent = `Soru ${Math.min(ctrl.stageIndex + 1, ctrl.stages.length)}/${ctrl.stages.length}`;
            ctrl.stageStepper.appendChild(label);

            for (let i = 0; i < ctrl.stages.length; i++) {
                if (i > 0) {
                    const line = document.createElement('span');
                    line.className = `py-step-connector${i <= completedThrough ? ' is-done' : ''}`;
                    ctrl.stageStepper.appendChild(line);
                }
                const dot = document.createElement('span');
                const isDone = i <= completedThrough;
                const isCurrent = i === ctrl.stageIndex && !isDone;
                dot.className = `py-step-dot${isDone ? ' is-done' : ''}${isCurrent ? ' is-current' : ''}`;
                dot.textContent = isDone ? '✓' : String(i + 1);
                ctrl.stageStepper.appendChild(dot);
            }
        },

        updateStatus(ctrl, msg, tone = 'neutral', showToast = true) {
            if (!ctrl.statusEl) return;
            ctrl.statusEl.textContent = msg;
            ctrl.statusEl.dataset.tone = tone;
            if (ctrl.toastTimer) {
                clearTimeout(ctrl.toastTimer);
                ctrl.toastTimer = null;
            }
            if (showToast && msg) {
                ctrl.statusEl.classList.remove('d-none');
                ctrl.statusEl.classList.add('is-toast-visible');
                if (tone !== 'error') {
                    ctrl.toastTimer = setTimeout(() => {
                        ctrl.statusEl.classList.remove('is-toast-visible');
                        ctrl.statusEl.classList.add('d-none');
                    }, 3200);
                }
            } else {
                ctrl.statusEl.classList.remove('is-toast-visible');
                ctrl.statusEl.classList.add('d-none');
            }
        },

        handleKeyDown(ctrl, e) {
            const modal = document.getElementById('celebrationModal');
            const isModalOpen = modal && (modal.style.display === 'flex' || modal.classList.contains('is-open'));
            if (isModalOpen) {
                if (e.key === 'Escape') {
                    modal.style.display = 'none';
                    modal.classList.remove('is-open');
                    return;
                }
                if (e.key === 'Tab') {
                    const focusables = modal.querySelectorAll('a[href], button:not([disabled]), [tabindex]:not([tabindex="-1"])');
                    if (focusables.length > 0) {
                        const first = focusables[0];
                        const last = focusables[focusables.length - 1];
                        if (e.shiftKey && document.activeElement === first) {
                            e.preventDefault();
                            last.focus();
                        } else if (!e.shiftKey && document.activeElement === last) {
                            e.preventDefault();
                            first.focus();
                        }
                    }
                    return;
                }
            }
            if (e.key === 'Escape' && ctrl.workspaceRoot?.classList.contains('is-drawer-open')) {
                ctrl._setDrawerOpen(false);
                return;
            }
            if (!isModalOpen && ctrl.mode === 'predict' && !e.ctrlKey && !e.metaKey && !e.altKey) {
                const tag = (document.activeElement && document.activeElement.tagName || '').toLowerCase();
                if (tag === 'input' || tag === 'textarea' || tag === 'select') return;
                const key = (e.key || '').toUpperCase();
                if (ctrl.world && Array.isArray(ctrl.world.branches)) {
                    const arrowMap = { ARROWLEFT: 'left', ARROWUP: 'straight', ARROWRIGHT: 'right', '1': 'left', '2': 'straight', '3': 'right' };
                    const mapped = arrowMap[key];
                    if (mapped && ctrl.world.branches.includes(mapped) && typeof ctrl.world.selectPrediction === 'function') {
                        e.preventDefault();
                        ctrl.world.selectPrediction(mapped);
                        return;
                    }
                }
                if (e.key === 'Enter' && tag !== 'button' && tag !== 'a' && ctrl.runBtn && !ctrl.runBtn.disabled) {
                    if (typeof ctrl.world?.getPrediction === 'function' && ctrl.world.getPrediction()) {
                        e.preventDefault();
                        ctrl.runProgram();
                    }
                }
            }
        },

        showCelebrationModal(ctrl) {
            const desc = document.getElementById('celebrationDesc');
            if (desc) {
                const totalTasks = parseInt(ctrl.workspaceRoot?.dataset?.totalTasks, 10) || 6;
                if (ctrl.taskId >= totalTasks) {
                    const completedCount = window.AcademyProgress
                        ? window.AcademyProgress.getProgress().completed.length
                        : totalTasks;
                    desc.textContent = `🏆 Final Karnesi: ${completedCount} / ${totalTasks} görev tamamlandı! Öğrenme (Görev 1–4) ve Karma Değerlendirme (Görev 5–6) aşamalarını başarıyla bitirdin!`;
                } else if (ctrl.taskId === 4) {
                    desc.textContent = 'Harika! Öğrenme bölümünü (Görev 1–4) bitirdin. 🏁 Değerlendirme Bölümü (Görev 5–6): Video ve ipucu kapalı, öğrendiklerini test etme zamanı!';
                } else {
                    desc.textContent = 'Süpersin! Kodun hatasız çalıştı, bir sonraki bölüme geçebilirsin!';
                }
            }

            const modal = document.getElementById('celebrationModal');
            if (modal) {
                modal.classList.remove('d-none');
                modal.classList.add('is-open');
                modal.style.display = 'flex';
                const focusTarget = modal.querySelector('a, button');
                if (focusTarget && typeof focusTarget.focus === 'function') {
                    focusTarget.focus();
                }
            }
        }
    };

    window.PythonAcademyUI = PythonAcademyUI;
})();
