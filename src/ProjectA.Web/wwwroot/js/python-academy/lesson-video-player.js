(function () {
    const STORAGE_PREFIX = 'puskul_video_seen_';

    function initLessonVideoPlayer() {
        const modal = document.getElementById('lessonVideoModal');
        if (!modal) return;

        const openBtn = document.getElementById('lessonVideoOpenBtn');
        const closeBtn = document.getElementById('lessonVideoCloseBtn');
        const skipBtn = document.getElementById('lessonVideoSkipBtn');
        const nativeVideo = document.getElementById('lessonVideoNative');
        const iframe = document.getElementById('lessonVideoIframe');
        const workspace = document.getElementById('pyAcademyWorkspace');

        const taskId = parseInt(workspace?.dataset?.taskId || '1', 10) || 1;
        const videoKey = modal.dataset.videoKey || 'default';
        const autoOpen = modal.dataset.videoAutoOpen === 'true';
        const storageKey = STORAGE_PREFIX + videoKey;
        let openedAtMs = 0;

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
            openedAtMs = Date.now();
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
            if (typeof window !== 'undefined' && typeof window.dispatchEvent === 'function' && typeof CustomEvent === 'function') {
                window.dispatchEvent(new CustomEvent('puskul:video-closed'));
            }
            sendVideoTelemetry(isSkip ? 'video_skip' : 'video_watch');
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
            nativeVideo.addEventListener('ended', function () {
                sendVideoTelemetry('video_watch');
            });
        }

        if (openBtn) {
            openBtn.addEventListener('click', openModal);
        }
        if (closeBtn) {
            closeBtn.addEventListener('click', function () { closeModal(false); });
        }
        if (skipBtn) {
            skipBtn.addEventListener('click', function () { closeModal(true); });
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
