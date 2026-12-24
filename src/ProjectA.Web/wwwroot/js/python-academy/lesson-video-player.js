(function () {
    const STORAGE_PREFIX = 'puskul_video_seen_';

    function initLessonVideoPlayer() {
        const modal = document.getElementById('lessonVideoModal');
        if (!modal) return;

        const openBtn = document.getElementById('lessonVideoOpenBtn');
        const closeBtn = document.getElementById('lessonVideoCloseBtn');
        const skipBtn = document.getElementById('lessonVideoSkipBtn');
        const nativeVideo = document.getElementById('lessonVideoNative');
        const loader = document.getElementById('lessonVideoLoader');
        const iframe = document.getElementById('lessonVideoIframe');
        const workspace = document.getElementById('pyAcademyWorkspace');
        const chapterButtons = typeof modal.querySelectorAll === 'function'
            ? Array.from(modal.querySelectorAll('.lesson-video-chapter-btn'))
            : [];

        const taskId = parseInt(workspace?.dataset?.taskId || '1', 10) || 1;
        const videoKey = modal.dataset.videoKey || 'default';
        const autoOpen = modal.dataset.videoAutoOpen === 'true';
        const storageKey = STORAGE_PREFIX + videoKey;
        const defaultSkipLabel = (skipBtn && skipBtn.textContent ? skipBtn.textContent.trim() : '') || '⏭️ Videoyu Atla / Göreve Başla';
        let openedAtMs = 0;
        let hasEnded = false;
        let pendingSeekSec = null;

        function setLoading(isLoading) {
            if (!loader) return;
            if (isLoading) {
                loader.classList.remove('d-none');
            } else {
                loader.classList.add('d-none');
            }
        }

        function applyPendingSeek() {
            if (!nativeVideo || pendingSeekSec === null) return;
            const target = pendingSeekSec;
            pendingSeekSec = null;
            try {
                nativeVideo.currentTime = target;
            } catch (_) { /* ignore */ }
            syncActiveChapter(target);
        }

        function syncActiveChapter(currentSec) {
            if (chapterButtons.length === 0) return;
            let activeIdx = 0;
            for (let i = 0; i < chapterButtons.length; i++) {
                const startSec = parseInt(chapterButtons[i].dataset?.chapterSeconds || '0', 10) || 0;
                if (currentSec >= startSec) {
                    activeIdx = i;
                }
            }
            chapterButtons.forEach((btn, idx) => {
                const isActive = idx === activeIdx;
                if (btn.classList && typeof btn.classList.toggle === 'function') {
                    btn.classList.toggle('is-active', isActive);
                }
                if (typeof btn.setAttribute === 'function') {
                    btn.setAttribute('aria-pressed', isActive ? 'true' : 'false');
                }
            });
        }

        function sendVideoTelemetry(eventType) {
            if (typeof window === 'undefined' || !window.StudentTelemetry || !openedAtMs) return;
            const elapsedSec = Math.max(0, Math.round((Date.now() - openedAtMs) / 1000));
            openedAtMs = 0;
            window.StudentTelemetry.sendEvent(taskId, eventType, elapsedSec);
        }

        function openModal() {
            if (iframe && iframe.dataset.embedSrc && !iframe.getAttribute('src')) {
                iframe.setAttribute('src', iframe.dataset.embedSrc);
            }
            if (nativeVideo) {
                const ready = typeof nativeVideo.readyState === 'number' ? nativeVideo.readyState : 0;
                const isPaused = nativeVideo.paused !== false;
                // preload="metadata" stops at readyState === 1 (HAVE_METADATA) while paused;
                // only show loader if metadata is not yet loaded or active playback is buffering.
                setLoading(ready < 1 || (!isPaused && ready < 3));
                syncActiveChapter(typeof nativeVideo.currentTime === 'number' ? nativeVideo.currentTime : 0);
            }
            openedAtMs = Date.now();
            hasEnded = false;
            if (skipBtn) {
                skipBtn.textContent = defaultSkipLabel;
                skipBtn.classList.remove('is-video-completed');
            }
            modal.classList.remove('d-none');
            if (typeof window !== 'undefined' && typeof window.dispatchEvent === 'function' && typeof CustomEvent === 'function') {
                window.dispatchEvent(new CustomEvent('puskul:video-opened'));
            }
            if (skipBtn && typeof skipBtn.focus === 'function') {
                skipBtn.focus();
            }
        }

        function closeModal(isSkip = false) {
            modal.classList.add('d-none');
            setLoading(false);
            if (typeof window !== 'undefined' && typeof window.dispatchEvent === 'function' && typeof CustomEvent === 'function') {
                window.dispatchEvent(new CustomEvent('puskul:video-closed'));
            }
            if (!hasEnded) {
                sendVideoTelemetry(isSkip ? 'video_skip' : 'video_watch');
            }
            try {
                sessionStorage.setItem(storageKey, '1');
            } catch (_) { /* ignore */ }

            if (nativeVideo && typeof nativeVideo.pause === 'function') {
                nativeVideo.pause();
            }
            if (iframe) {
                iframe.setAttribute('src', '');
            }
        }

        if (nativeVideo) {
            ['waiting', 'seeking'].forEach((ev) => {
                nativeVideo.addEventListener(ev, () => setLoading(true));
            });
            nativeVideo.addEventListener('loadstart', () => {
                const ready = typeof nativeVideo.readyState === 'number' ? nativeVideo.readyState : 0;
                if (ready < 1) setLoading(true);
            });
            nativeVideo.addEventListener('loadedmetadata', () => {
                setLoading(false);
                applyPendingSeek();
            });
            ['loadeddata', 'canplay', 'canplaythrough', 'playing', 'seeked', 'pause', 'error'].forEach((ev) => {
                nativeVideo.addEventListener(ev, () => setLoading(false));
            });
            nativeVideo.addEventListener('timeupdate', function () {
                syncActiveChapter(typeof nativeVideo.currentTime === 'number' ? nativeVideo.currentTime : 0);
            });
            nativeVideo.addEventListener('ended', function () {
                setLoading(false);
                hasEnded = true;
                sendVideoTelemetry('video_watch');
                if (skipBtn) {
                    skipBtn.textContent = '✅ Göreve Başla!';
                    skipBtn.classList.add('is-video-completed');
                }
            });
        }

        chapterButtons.forEach((btn) => {
            btn.addEventListener('click', function () {
                if (!nativeVideo) return;
                const targetSec = parseInt(btn.dataset?.chapterSeconds || '0', 10) || 0;
                const ready = typeof nativeVideo.readyState === 'number' ? nativeVideo.readyState : 0;
                if (ready >= 1) {
                    pendingSeekSec = null;
                    try {
                        nativeVideo.currentTime = targetSec;
                    } catch (_) { /* ignore */ }
                } else {
                    pendingSeekSec = targetSec;
                    setLoading(true);
                    if (typeof nativeVideo.load === 'function') {
                        nativeVideo.load();
                    }
                }
                syncActiveChapter(targetSec);
                if (typeof nativeVideo.play === 'function') {
                    const playPromise = nativeVideo.play();
                    if (playPromise && typeof playPromise.catch === 'function') {
                        playPromise.catch(() => { /* ignore autoplay restriction */ });
                    }
                }
            });
        });

        if (openBtn) {
            openBtn.addEventListener('click', openModal);
        }
        if (closeBtn) {
            closeBtn.addEventListener('click', function () { closeModal(false); });
        }
        if (skipBtn) {
            skipBtn.addEventListener('click', function () { closeModal(!hasEnded); });
        }

        modal.addEventListener('click', function (e) {
            if (e.target === modal) {
                closeModal(false);
            }
        });

        document.addEventListener('keydown', function (e) {
            if (modal.classList.contains('d-none')) return;
            if (e.key === 'Escape') {
                closeModal(false);
                return;
            }
            if (e.key === 'Tab' && typeof modal.querySelectorAll === 'function') {
                const focusables = modal.querySelectorAll('a[href], button:not([disabled]), iframe, video, [tabindex]:not([tabindex="-1"])');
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
            }
        });

        let alreadySeen = false;
        try {
            alreadySeen = sessionStorage.getItem(storageKey) === '1';
        } catch (_) { /* ignore */ }

        if (autoOpen && !alreadySeen) {
            openModal();
        }
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', initLessonVideoPlayer);
    } else {
        initLessonVideoPlayer();
    }
})();
