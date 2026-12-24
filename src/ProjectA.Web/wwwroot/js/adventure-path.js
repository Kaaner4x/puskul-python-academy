/**
 * RhythmCode (Püskül) - Chapter-Based Full-Screen S-Path Adventure Map Controller (SOLID / SRP)
 * Manages full-viewport horizontal scroll-snap chapter slides (100vw x 100dvh),
 * compact bottom chapter switcher, smooth semicircular U-turn SVG game trails,
 * node/gate states, student progress sync, and chapter celebrations.
 */
class AdventurePathUI {
    constructor(config) {
        this.chapterId = config.chapterId || 0;
        this.isAcademy = config.progressMode === 'academy';
        this.progressStore = this.isAcademy ? window.AcademyProgress : window.ProgressManager;
        this.root = document.getElementById('adventurePageRoot');
        this.viewport = document.getElementById('adventureViewport');
        this.worldTrack = document.getElementById('adventureWorldTrack');
        this.prevBtn = document.getElementById('panoramaPrevBtn');
        this.nextBtn = document.getElementById('panoramaNextBtn');
        this.slides = Array.from(document.querySelectorAll('.panorama-biome'));
        this.switcherTabs = Array.from(document.querySelectorAll('.chapter-switcher-tab'));
        this.nodes = Array.from(document.querySelectorAll('.panorama-node-wrapper'));
        this.chapterGates = Array.from(document.querySelectorAll('.panorama-gate[data-gate-chapter]'));
        this.currentSlideIndex = 0;
        this.dragStartSlideIndex = 0;
        this.programmaticScrollUntil = 0;
        this.programmaticScrollTimer = null;
        this.userNavigated = false;
        this.resizeTimer = null;
        this.roadRafId = null;
        this.roadObserver = null;
        this.wheelLockUntil = 0;
        this.isDragging = false;
        this.dragMoved = false;
    }

    init() {
        const activeNodeElement = this.applyNodeStates();
        this.updateChapterGates();
        this.checkChapterCheer();
        this.setupCameraControls();
        this.setupRoadResizeObserver();

        requestAnimationFrame(() => {
            this.scrollToSlideForNode(activeNodeElement, false);
            this.renderAllChapterRoads();
            this.updateNavigationState();
        });

        if (document.fonts && document.fonts.ready) {
            document.fonts.ready.then(() => {
                this.scheduleRoadRender();
            });
        }

        this._onResize = () => {
            clearTimeout(this.resizeTimer);
            this.resizeTimer = setTimeout(() => {
                this.goToChapter(this.currentSlideIndex, false);
                this.renderAllChapterRoads();
                this.updateNavigationState();
            }, 120);
        };
        window.addEventListener('resize', this._onResize);

        if (this.isAcademy) {
            this._onStudentSynced = (ev) => {
                const detail = ev && ev.detail ? ev.detail : null;
                if (detail && Array.isArray(detail.completedTaskIds) && this.root) {
                    const completedSet = new Set(detail.completedTaskIds.map((id) => parseInt(id, 10)).filter((n) => !Number.isNaN(n)));
                    const total = parseInt(detail.totalTasks, 10) || this.nodes.length || 6;
                    let computedMax = total;
                    for (let id = 1; id <= total; id++) {
                        if (!completedSet.has(id)) {
                            computedMax = id;
                            break;
                        }
                    }
                    this.root.setAttribute('data-server-max-unlocked', String(computedMax));
                }
                const syncedActiveNode = this.applyNodeStates();
                this.updateChapterGates();
                if (!this.userNavigated && syncedActiveNode) {
                    this.scrollToSlideForNode(syncedActiveNode, false);
                }
                this.scheduleRoadRender();
                this.updateNavigationState();
            };
            window.addEventListener('puskul:student-state-synced', this._onStudentSynced);
        }

        this._onPageHide = () => this.destroy();
        window.addEventListener('pagehide', this._onPageHide);
    }

    setupRoadResizeObserver() {
        if (typeof ResizeObserver === 'undefined') return;
        this.roadObserver = new ResizeObserver(() => {
            this.scheduleRoadRender();
        });
        this.slides.forEach((slide) => {
            const canvas = slide.querySelector('.chapter-map-canvas');
            if (canvas) {
                this.roadObserver.observe(canvas);
            }
        });
    }

    scheduleRoadRender() {
        if (this.roadRafId) return;
        this.roadRafId = requestAnimationFrame(() => {
            this.roadRafId = null;
            this.renderAllChapterRoads();
        });
    }

    applyNodeStates() {
        const store = this.progressStore;
        const activeTaskId = store
            ? store.getActiveTaskForChapter(this.chapterId)
            : 1;

        let activeNodeElement = null;
        const chapterTotals = new Map();
        const chapterCompleted = new Map();

        const serverMaxUnlockedAttr = parseInt((this.root && this.root.getAttribute('data-server-max-unlocked')) || '0', 10);
        const hasServerLock = !Number.isNaN(serverMaxUnlockedAttr) && serverMaxUnlockedAttr >= 1;

        this.nodes.forEach((node) => {
            const taskId = parseInt(node.getAttribute('data-task-id'), 10);
            const chId = parseInt(node.getAttribute('data-chapter-id'), 10) || 0;
            const isCompleted = store
                ? store.isTaskCompleted(taskId)
                : false;
            const clientUnlocked = store
                ? store.isTaskUnlocked(taskId)
                : (taskId === 1);
            const isUnlocked = hasServerLock
                ? (taskId <= serverMaxUnlockedAttr)
                : clientUnlocked;

            chapterTotals.set(chId, (chapterTotals.get(chId) || 0) + 1);
            if (isCompleted) {
                chapterCompleted.set(chId, (chapterCompleted.get(chId) || 0) + 1);
            }

            const card = document.getElementById(`taskCard-${taskId}`);
            const lockBadge = document.getElementById(`lockBadge-${taskId}`);
            const starBadge = document.getElementById(`starBadge-${taskId}`);
            const indicator = document.getElementById(`puskulIndicator-${taskId}`);

            node.classList.remove('is-completed', 'is-unlocked', 'is-locked', 'is-active');
            if (starBadge) starBadge.style.display = 'none';
            if (indicator) indicator.style.display = 'none';
            if (card) {
                card.removeAttribute('tabindex');
                card.removeAttribute('aria-disabled');
            }

            if (isCompleted) {
                node.classList.add('is-completed');
                if (lockBadge) lockBadge.style.display = 'none';
                if (starBadge) starBadge.style.display = 'flex';
            } else if (isUnlocked) {
                node.classList.add('is-unlocked');
                if (lockBadge) lockBadge.style.display = 'none';
            } else {
                node.classList.add('is-locked');
                if (lockBadge) lockBadge.style.display = 'flex';
                if (card) {
                    card.setAttribute('tabindex', '-1');
                    card.setAttribute('aria-disabled', 'true');
                    if (!card.dataset.lockListenerBound) {
                        card.dataset.lockListenerBound = '1';
                        card.addEventListener('click', (e) => {
                            if (node.classList.contains('is-locked')) {
                                e.preventDefault();
                                this.triggerLockedFeedback(node);
                            }
                        });
                    }
                }
            }

            if (taskId === activeTaskId) {
                node.classList.add('is-active');
                if (indicator) indicator.style.display = 'flex';
                activeNodeElement = node;
            }
        });

        chapterTotals.forEach((total, chId) => {
            const done = chapterCompleted.get(chId) || 0;
            const pill = document.querySelector(`[data-chapter-progress="${chId}"]`);
            if (pill) {
                pill.textContent = `${done} / ${total}`;
            }
            const tab = document.querySelector(`.chapter-switcher-tab[data-chapter-id="${chId}"]`);
            if (tab) {
                tab.classList.toggle('is-completed', total > 0 && done >= total);
            }
        });

        return activeNodeElement;
    }

    setupCameraControls() {
        if (!this.viewport) return;

        // 1. Alt bölüm geçiş çubuğu sekmeleri
        this.switcherTabs.forEach((tab) => {
            tab.addEventListener('click', () => {
                const idx = parseInt(tab.getAttribute('data-slide-index'), 10);
                if (!Number.isNaN(idx)) {
                    this.userNavigated = true;
                    this.goToChapter(idx, true);
                }
            });
        });

        // 2. Sağ / sol bölüm geçiş okları
        if (this.prevBtn) {
            this.prevBtn.addEventListener('click', () => {
                this.userNavigated = true;
                this.goToChapter(this.currentSlideIndex - 1, true);
            });
        }
        if (this.nextBtn) {
            this.nextBtn.addEventListener('click', () => {
                this.userNavigated = true;
                this.goToChapter(this.currentSlideIndex + 1, true);
            });
        }

        // 3. Masaüstünde fare tekerleği ile bölüm değiştirme (dikey kaydırması olan mobil sahneyi bozmadan)
        this.viewport.addEventListener(
            'wheel',
            (e) => {
                const activeSlide = this.slides[this.currentSlideIndex];
                const stage = activeSlide ? activeSlide.querySelector('.chapter-map-stage') : null;
                const stageNeedsVerticalScroll = stage && stage.scrollHeight > stage.clientHeight + 4;

                if (stageNeedsVerticalScroll && Math.abs(e.deltaY) >= Math.abs(e.deltaX)) {
                    return;
                }

                const primaryDelta = Math.abs(e.deltaX) > Math.abs(e.deltaY) ? e.deltaX : e.deltaY;
                if (Math.abs(primaryDelta) < 12) return;

                e.preventDefault();
                const now = Date.now();
                if (now < this.wheelLockUntil) return;
                this.wheelLockUntil = now + 520;
                this.userNavigated = true;

                if (primaryDelta > 0) {
                    this.goToChapter(this.currentSlideIndex + 1, true);
                } else {
                    this.goToChapter(this.currentSlideIndex - 1, true);
                }
            },
            { passive: false }
        );

        // 4. Fare ile tutup sürükleyerek slayt değiştirme (Drag-to-Swipe)
        let startX = 0;
        let startScrollLeft = 0;
        let lastDx = 0;

        this.viewport.addEventListener('dragstart', (e) => {
            e.preventDefault();
        });

        this.viewport.addEventListener('pointerdown', (e) => {
            if (e.pointerType !== 'mouse' || e.button !== 0) return;
            this.isDragging = true;
            this.dragMoved = false;
            this.dragStartSlideIndex = this.currentSlideIndex;
            this.programmaticScrollUntil = 0;
            startX = e.clientX;
            lastDx = 0;
            startScrollLeft = this.viewport.scrollLeft;
            this.viewport.classList.add('is-dragging');
        });

        window.addEventListener('pointermove', (e) => {
            if (!this.isDragging) return;
            const dx = e.clientX - startX;
            lastDx = dx;
            if (Math.abs(dx) > 8) this.dragMoved = true;
            this.viewport.scrollLeft = startScrollLeft - dx;
        });

        const finishMouseDrag = () => {
            if (!this.isDragging) return;
            this.isDragging = false;
            this.viewport.classList.remove('is-dragging');

            if (this.dragMoved) {
                this.userNavigated = true;
                const slideWidth = Math.max(1, this.viewport.clientWidth);
                const threshold = Math.min(120, slideWidth * 0.14);
                let targetIndex = this.dragStartSlideIndex;
                if (lastDx <= -threshold) {
                    targetIndex = this.dragStartSlideIndex + 1;
                } else if (lastDx >= threshold) {
                    targetIndex = this.dragStartSlideIndex - 1;
                }
                this.goToChapter(targetIndex, true);

                setTimeout(() => {
                    this.dragMoved = false;
                }, 40);
            }
        };

        window.addEventListener('pointerup', finishMouseDrag);
        window.addEventListener('pointercancel', finishMouseDrag);
        window.addEventListener('blur', finishMouseDrag);

        // Sürükleme sonrası yanlışlıkla göreve tıklamayı engelle
        this.viewport.addEventListener(
            'click',
            (e) => {
                if (this.dragMoved) {
                    e.preventDefault();
                    e.stopPropagation();
                }
            },
            true
        );

        // 5. Klavye yön tuşları ile bölüm geçişi
        document.addEventListener('keydown', (e) => {
            const modal = document.getElementById('chapterCheerModal');
            if (modal && modal.style.display === 'flex') return;

            if (e.key === 'ArrowRight') {
                e.preventDefault();
                this.userNavigated = true;
                this.goToChapter(this.currentSlideIndex + 1, true);
            } else if (e.key === 'ArrowLeft') {
                e.preventDefault();
                this.userNavigated = true;
                this.goToChapter(this.currentSlideIndex - 1, true);
            }
        });

        // 6. Kaydırma konumuna göre aktif bölümü ve okları güncelle
        this.viewport.addEventListener('scroll', () => this.updateNavigationState(), { passive: true });
        this.viewport.addEventListener(
            'scrollend',
            () => {
                this.programmaticScrollUntil = 0;
                this.updateNavigationState();
            },
            { passive: true }
        );
    }

    goToChapter(index, smooth = true) {
        if (!this.viewport || !this.slides.length) return;
        const clamped = Math.max(0, Math.min(this.slides.length - 1, index));
        this.currentSlideIndex = clamped;

        if (smooth) {
            this.programmaticScrollUntil = Date.now() + 650;
            clearTimeout(this.programmaticScrollTimer);
            this.programmaticScrollTimer = setTimeout(() => {
                this.programmaticScrollUntil = 0;
            }, 680);
        } else {
            this.programmaticScrollUntil = 0;
        }

        const targetLeft = clamped * this.viewport.clientWidth;
        this.viewport.scrollTo({
            left: targetLeft,
            behavior: smooth ? 'smooth' : 'auto'
        });

        this.syncSwitcherUI(clamped);
    }

    scrollToSlideForNode(node, smooth = false) {
        if (!node) {
            this.goToChapter(0, smooth);
            return;
        }
        const parentSlide = node.closest('.panorama-biome');
        const idx = parentSlide ? this.slides.indexOf(parentSlide) : 0;
        this.goToChapter(idx >= 0 ? idx : 0, smooth);

        // Mobilde dikey kaydırma varsa yalnızca sahnenin kendi dikey kaydırmasını ayarla
        if (parentSlide) {
            const stage = parentSlide.querySelector('.chapter-map-stage');
            if (stage && stage.scrollHeight > stage.clientHeight + 4) {
                const stageRect = stage.getBoundingClientRect();
                const nodeRect = node.getBoundingClientRect();
                const targetTop = stage.scrollTop + (nodeRect.top - stageRect.top) - (stage.clientHeight - nodeRect.height) / 2;
                stage.scrollTo({
                    top: Math.max(0, targetTop),
                    behavior: smooth ? 'smooth' : 'auto'
                });
            }
        }
    }

    updateNavigationState() {
        if (!this.viewport || !this.slides.length) return;
        if (this.isDragging || Date.now() < this.programmaticScrollUntil) return;
        const slideWidth = Math.max(1, this.viewport.clientWidth);
        const computedIndex = Math.max(
            0,
            Math.min(this.slides.length - 1, Math.round(this.viewport.scrollLeft / slideWidth))
        );
        this.currentSlideIndex = computedIndex;
        this.syncSwitcherUI(computedIndex);
    }

    syncSwitcherUI(activeIndex) {
        this.switcherTabs.forEach((tab, idx) => {
            const isActive = idx === activeIndex;
            tab.classList.toggle('is-active', isActive);
            tab.setAttribute('aria-selected', isActive ? 'true' : 'false');
        });

        if (this.prevBtn) {
            this.prevBtn.classList.toggle('is-hidden', activeIndex <= 0);
        }
        if (this.nextBtn) {
            this.nextBtn.classList.toggle('is-hidden', activeIndex >= this.slides.length - 1);
        }
    }

    renderAllChapterRoads() {
        this.slides.forEach((slide) => {
            this.renderChapterRoad(slide);
        });
    }

    renderChapterRoad(slide) {
        const canvas = slide.querySelector('.chapter-map-canvas');
        const svg = slide.querySelector('.chapter-road-svg');
        if (!canvas || !svg) return;

        const chapterNodes = Array.from(slide.querySelectorAll('.panorama-node-wrapper'))
            .sort((a, b) => {
                const ai = parseInt(a.getAttribute('data-local-index') || '0', 10);
                const bi = parseInt(b.getAttribute('data-local-index') || '0', 10);
                return ai - bi;
            });

        if (chapterNodes.length < 2) {
            svg.replaceChildren();
            return;
        }

        const canvasRect = canvas.getBoundingClientRect();
        const width = Math.max(1, Math.round(canvas.scrollWidth || canvasRect.width));
        const height = Math.max(1, Math.round(canvas.scrollHeight || canvasRect.height));
        if (width <= 1 || height <= 1) return;

        svg.setAttribute('viewBox', `0 0 ${width} ${height}`);
        svg.setAttribute('width', width);
        svg.setAttribute('height', height);

        const points = chapterNodes.map((wrapper) => {
            const target = wrapper.querySelector('.node-badge-circle') || wrapper;
            const rect = target.getBoundingClientRect();
            return {
                x: rect.left - canvasRect.left + rect.width / 2,
                y: rect.top - canvasRect.top + rect.height / 2,
                isCompleted: wrapper.classList.contains('is-completed'),
                isUnlocked: wrapper.classList.contains('is-unlocked') || wrapper.classList.contains('is-active')
            };
        });

        const { fullPath, completedPath } = this.buildSnakePathData(points, width);

        svg.replaceChildren();
        if (!fullPath) return;

        this.appendPath(svg, fullPath, 'panorama-road-shadow');
        this.appendPath(svg, fullPath, 'panorama-road-border');
        this.appendPath(svg, fullPath, 'panorama-road-surface');
        this.appendPath(svg, fullPath, 'panorama-road-dashes');

        if (completedPath) {
            this.appendPath(svg, completedPath, 'panorama-road-completed');
            this.appendPath(svg, completedPath, 'panorama-road-completed-highlight');
        }
    }

    buildSnakePathData(points, canvasWidth) {
        if (!points || points.length < 2) {
            return { fullPath: '', completedPath: '' };
        }

        const rowThreshold = 22;
        let fullPath = `M ${points[0].x.toFixed(1)} ${points[0].y.toFixed(1)}`;
        let completedPath = '';
        let lastCompletedEndIndex = -1;
        let currentRowDirection = 1;

        for (let i = 0; i < points.length - 1; i++) {
            const p1 = points[i];
            const p2 = points[i + 1];
            const prev = i > 0 ? points[i - 1] : null;
            const dy = p2.y - p1.y;

            let segment = '';
            if (Math.abs(dy) < rowThreshold) {
                currentRowDirection = p2.x >= p1.x ? 1 : -1;
                segment = ` L ${p2.x.toFixed(1)} ${p2.y.toFixed(1)}`;
            } else {
                const dir = (prev && Math.abs(p1.y - prev.y) < rowThreshold)
                    ? (p1.x >= prev.x ? 1 : -1)
                    : currentRowDirection;

                const ry = Math.abs(dy) / 2;
                const edgeMargin = 16;
                const turnX = dir === 1 ? Math.max(p1.x, p2.x) : Math.min(p1.x, p2.x);
                const availableSpace = dir === 1
                    ? (canvasWidth - turnX - edgeMargin)
                    : (turnX - edgeMargin);
                const rx = Math.max(12, Math.min(ry, Math.max(12, availableSpace)));
                const sweepFlag = dir === 1 ? 1 : 0;

                if (Math.abs(turnX - p1.x) > 0.5) {
                    segment += ` L ${turnX.toFixed(1)} ${p1.y.toFixed(1)}`;
                }
                segment += ` A ${rx.toFixed(1)} ${ry.toFixed(1)} 0 0 ${sweepFlag} ${turnX.toFixed(1)} ${p2.y.toFixed(1)}`;
                if (Math.abs(p2.x - turnX) > 0.5) {
                    segment += ` L ${p2.x.toFixed(1)} ${p2.y.toFixed(1)}`;
                }

                currentRowDirection = -dir;
            }

            fullPath += segment;

            const isSegmentCompleted = p1.isCompleted && (p2.isCompleted || p2.isUnlocked);
            if (isSegmentCompleted) {
                if (lastCompletedEndIndex !== i) {
                    completedPath += `${completedPath ? ' ' : ''}M ${p1.x.toFixed(1)} ${p1.y.toFixed(1)}`;
                }
                completedPath += segment;
                lastCompletedEndIndex = i + 1;
            }
        }

        return { fullPath, completedPath };
    }

    appendPath(svg, d, className) {
        const path = document.createElementNS('http://www.w3.org/2000/svg', 'path');
        path.setAttribute('d', d);
        path.setAttribute('class', className);
        svg.appendChild(path);
    }

    updateChapterGates() {
        if (!this.chapterGates.length) return;
        const firstTaskByChapter = this.isAcademy
            ? { 1: 1, 2: 16, 3: 31 }
            : { 1: 1, 2: 11, 3: 23, 4: 31 };
        const store = this.progressStore;

        this.chapterGates.forEach((gate) => {
            const chapterNum = parseInt(gate.getAttribute('data-gate-chapter'), 10);
            const firstTask = firstTaskByChapter[chapterNum] || 1;
            const isUnlocked = !store || store.isTaskUnlocked(firstTask);
            gate.classList.toggle('is-gate-unlocked', isUnlocked);

            const pill = gate.querySelector('.panorama-gate-state');
            if (pill) {
                pill.textContent = isUnlocked ? '🔓' : '🔒';
            }
        });
    }

    checkChapterCheer() {
        const modal = document.getElementById('chapterCheerModal');
        const closeBtn = document.getElementById('cheerCloseBtn');
        const cheerMsg = document.getElementById('cheerMessage');
        if (!modal || !closeBtn) return;

        const closeModal = () => {
            modal.style.display = 'none';
        };

        closeBtn.addEventListener('click', closeModal);
        this._onCheerKeyDown = (e) => {
            if (modal.style.display === 'flex') {
                if (e.key === 'Escape') {
                    closeModal();
                } else if (e.key === 'Tab') {
                    e.preventDefault();
                    closeBtn.focus();
                }
            }
        };
        document.addEventListener('keydown', this._onCheerKeyDown);

        const store = this.progressStore;
        if (!store) return;

        const chapterCelebrations = this.isAcademy
            ? [
                {
                    id: 1,
                    message: 'Efsanesin! 10 Python görevini tamamlayarak Yol Ayrımı Ustası oldun! 🐍👑'
                }
            ]
            : [
                {
                    id: 4,
                    message: 'İnanılmazsın! Tüm görevleri bitirip Büyük Macera Ustası oldun! 👑🎉'
                },
                {
                    id: 3,
                    message: 'Müthişsin! 3. Bölüm Döngü Labirenti\'ni ustalıkla tamamladın! 🏰✨'
                },
                {
                    id: 2,
                    message: 'Harikasın! 2. Bölüm İkili Kod Devresi\'ni fethettin! 🔁🚀'
                },
                {
                    id: 1,
                    message: 'Harikasın! 1. Bölümün ritmini tamamladın! 💡🚀'
                }
            ];

        for (const item of chapterCelebrations) {
            if (store.isChapterCompleted(item.id) && !store.hasCelebratedChapter(item.id)) {
                store.markChapterCelebrated(item.id);
                if (cheerMsg) cheerMsg.textContent = item.message;
                modal.style.display = 'flex';
                closeBtn.focus();
                break;
            }
        }
    }

    triggerLockedFeedback(node) {
        node.classList.remove('is-shaking');
        void node.offsetWidth;
        node.classList.add('is-shaking');

        if (window.RhythmMixer) {
            window.RhythmMixer.playNote('Re', 0.15, 'sawtooth', 0.15);
        }
    }

    destroy() {
        if (this.resizeTimer) {
            clearTimeout(this.resizeTimer);
            this.resizeTimer = null;
        }
        if (this.programmaticScrollTimer) {
            clearTimeout(this.programmaticScrollTimer);
            this.programmaticScrollTimer = null;
        }
        if (this.roadRafId) {
            cancelAnimationFrame(this.roadRafId);
            this.roadRafId = null;
        }
        if (this.roadObserver) {
            this.roadObserver.disconnect();
            this.roadObserver = null;
        }
        if (this._onResize) {
            window.removeEventListener('resize', this._onResize);
            this._onResize = null;
        }
        if (this._onStudentSynced) {
            window.removeEventListener('puskul:student-state-synced', this._onStudentSynced);
            this._onStudentSynced = null;
        }
        if (this._onPageHide) {
            window.removeEventListener('pagehide', this._onPageHide);
            this._onPageHide = null;
        }
        if (this._onCheerKeyDown) {
            document.removeEventListener('keydown', this._onCheerKeyDown);
            this._onCheerKeyDown = null;
        }
    }
}

if (typeof window !== 'undefined') {
    window.AdventurePathUI = AdventurePathUI;

    document.addEventListener('DOMContentLoaded', () => {
        const root = document.getElementById('adventurePageRoot');
        if (root) {
            const chapterId = parseInt(root.dataset.chapterId || '0', 10) || 0;
            const progressMode = root.dataset.progressMode || 'adventure';
            const pathUI = new AdventurePathUI({ chapterId, progressMode });
            pathUI.init();
        }
    });
}

if (typeof module !== 'undefined' && module.exports) {
    module.exports = { AdventurePathUI };
}
