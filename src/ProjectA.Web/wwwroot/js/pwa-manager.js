/**
 * RhythmCode (Püskül) - PWA Lifecycle & Install Prompt Manager
 * Handles Service Worker registration, install button visibility, and offline status banner.
 */
(function () {
    class PwaManager {
        constructor() {
            this.deferredPrompt = null;
            this.installBtn = null;
            this.bannerEl = null;
        }

        init() {
            this._registerServiceWorker();
            this._setupInstallPrompt();
            this._setupConnectivityBanner();
        }

        _registerServiceWorker() {
            if (typeof navigator === 'undefined' || !('serviceWorker' in navigator)) return;

            let reloadedForUpdate = false;
            navigator.serviceWorker.addEventListener('controllerchange', () => {
                if (!reloadedForUpdate) {
                    reloadedForUpdate = true;
                    window.location.reload();
                }
            });

            window.addEventListener('load', () => {
                navigator.serviceWorker.register('/sw.js', { scope: '/' }).then((registration) => {
                    if (registration.waiting && navigator.serviceWorker.controller) {
                        this._showUpdateBanner(registration.waiting);
                    }
                    registration.addEventListener('updatefound', () => {
                        const newWorker = registration.installing;
                        if (!newWorker) return;
                        newWorker.addEventListener('statechange', () => {
                            if (newWorker.state === 'installed' && navigator.serviceWorker.controller) {
                                this._showUpdateBanner(newWorker);
                            }
                        });
                    });
                }).catch((err) => {
                    console.warn('Service Worker kaydı başarısız:', err);
                });
            });
        }

        _showUpdateBanner(waitingWorker) {
            if (document.getElementById('pwaUpdateBanner')) return;
            const toast = document.createElement('div');
            toast.id = 'pwaUpdateBanner';
            toast.className = 'pwa-update-banner';
            toast.setAttribute('role', 'status');
            toast.setAttribute('aria-live', 'polite');

            const text = document.createElement('span');
            text.textContent = 'Yeni sürüm hazır! Güncellemek için yenile.';

            const reloadBtn = document.createElement('button');
            reloadBtn.type = 'button';
            reloadBtn.className = 'pwa-update-reload-btn';
            reloadBtn.textContent = 'Yenile';
            reloadBtn.addEventListener('click', () => {
                if (waitingWorker && typeof waitingWorker.postMessage === 'function') {
                    waitingWorker.postMessage({ type: 'SKIP_WAITING' });
                } else {
                    window.location.reload();
                }
            });

            toast.appendChild(text);
            toast.appendChild(reloadBtn);
            document.body.appendChild(toast);
        }

        _isIosSafariNonStandalone() {
            if (typeof navigator === 'undefined' || typeof window === 'undefined') return false;
            const ua = navigator.userAgent || '';
            const isIos = /iPad|iPhone|iPod/.test(ua) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
            const isStandalone = window.matchMedia?.('(display-mode: standalone)').matches || window.navigator.standalone === true;
            return isIos && !isStandalone;
        }

        _showIosInstallHint() {
            if (document.getElementById('pwaIosHintBanner')) return;
            const banner = document.createElement('div');
            banner.id = 'pwaIosHintBanner';
            banner.className = 'pwa-update-banner';
            banner.setAttribute('role', 'status');
            banner.setAttribute('aria-live', 'polite');

            const text = document.createElement('span');
            text.textContent = 'Yüklemek için Paylaş simgesine dokunup "Ana Ekrana Ekle" seç.';

            const closeBtn = document.createElement('button');
            closeBtn.type = 'button';
            closeBtn.className = 'pwa-update-reload-btn';
            closeBtn.textContent = 'Tamam';
            closeBtn.addEventListener('click', () => banner.remove());

            banner.appendChild(text);
            banner.appendChild(closeBtn);
            document.body.appendChild(banner);
        }

        _setupInstallPrompt() {
            this.installBtn = document.getElementById('pwaInstallBtn');

            if (this.installBtn && this._isIosSafariNonStandalone()) {
                this.installBtn.classList.remove('d-none');
            }

            window.addEventListener('beforeinstallprompt', (event) => {
                event.preventDefault();
                this.deferredPrompt = event;
                if (this.installBtn) {
                    this.installBtn.classList.remove('d-none');
                }
            });

            if (this.installBtn) {
                this.installBtn.addEventListener('click', async () => {
                    if (!this.deferredPrompt) {
                        if (this._isIosSafariNonStandalone()) {
                            this._showIosInstallHint();
                        }
                        return;
                    }
                    this.deferredPrompt.prompt();
                    try {
                        await this.deferredPrompt.userChoice;
                    } catch (_) {
                        // Ignore dismissed prompt errors
                    }
                    this.deferredPrompt = null;
                    this.installBtn.classList.add('d-none');
                });
            }

            window.addEventListener('appinstalled', () => {
                this.deferredPrompt = null;
                if (this.installBtn) {
                    this.installBtn.classList.add('d-none');
                }
            });
        }

        _setupConnectivityBanner() {
            const updateStatus = () => {
                if (typeof navigator === 'undefined') return;
                const isOffline = navigator.onLine === false;

                if (isOffline) {
                    if (!this.bannerEl) {
                        this.bannerEl = document.createElement('div');
                        this.bannerEl.className = 'pwa-offline-banner';
                        this.bannerEl.setAttribute('role', 'status');
                        this.bannerEl.setAttribute('aria-live', 'polite');
                        this.bannerEl.textContent = 'Çevrimdışı moddasın — Kayıtlı görevler çalışmaya devam eder.';
                        document.body.appendChild(this.bannerEl);
                    }
                } else if (this.bannerEl && this.bannerEl.parentNode) {
                    this.bannerEl.parentNode.removeChild(this.bannerEl);
                    this.bannerEl = null;
                }
            };

            window.addEventListener('offline', updateStatus);
            window.addEventListener('online', updateStatus);
            updateStatus();
        }
    }

    const pwaManager = new PwaManager();
    window.PwaManager = pwaManager;

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', () => pwaManager.init());
    } else {
        pwaManager.init();
    }
})();
