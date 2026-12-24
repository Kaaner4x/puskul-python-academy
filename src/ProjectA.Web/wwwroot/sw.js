const CACHE_VERSION = 'puskul-python-pwa-v51';
const OFFLINE_URL = '/offline.html';

const NO_CACHE_PREFIXES = ['/health', '/admin', '/katil', '/v1', '/v2', '/akademi', '/academy', '/api/', '/videos/'];

const LAZY_LOVE_ASSETS = new Set([
    '/love/stage.html',
    '/love/stage-boot.js',
    '/love/game.js',
    '/love/game.data',
    '/love/love.js',
    '/love/love.wasm'
]);

const PRECACHE_ASSETS = [
    '/',
    '/offline.html',
    '/manifest.json',
    '/css/site.css',
    '/css/home.css',
    '/css/adventure-path.css',
    '/css/python-academy.css',
    '/lib/bootstrap/dist/css/bootstrap.min.css',
    '/lib/bootstrap/dist/js/bootstrap.bundle.min.js',
    '/js/progress-manager.js',
    '/js/audio-engine.js',
    '/js/site.js',
    '/js/pwa-manager.js',
    '/js/adventure-path.js',
    '/js/python-academy/levels-ch1.js',
    '/js/python-academy/love-stage-bridge.js',
    '/js/python-academy/path-fork-engine.js',
    '/js/python-academy/python-code-glossary.js',
    '/js/python-academy/python-slot-editor.js',
    '/js/python-academy/python-ast-runner.js',
    '/js/python-academy/python-puskul-guide.js',
    '/js/python-academy/python-academy-ui.js',
    '/js/python-academy/python-academy-controller.js',
    '/js/python-academy/lesson-video-player.js',
    '/js/student-telemetry.js',
    '/img/firca.svg',
    '/img/firca-yuz.svg',
    '/img/firca-fikir.svg',
    '/icons/icon-192.png',
    '/icons/icon-512.png'
];

self.addEventListener('install', (event) => {
    event.waitUntil(
        caches.open(CACHE_VERSION).then((cache) =>
            Promise.allSettled(
                PRECACHE_ASSETS.map((url) =>
                    cache.add(new Request(url, { cache: 'reload' })).catch(() => null)
                )
            )
        ).then(() => self.skipWaiting())
    );
});

self.addEventListener('message', (event) => {
    if (event.data && event.data.type === 'SKIP_WAITING') {
        self.skipWaiting();
    }
});

self.addEventListener('activate', (event) => {
    event.waitUntil(
        caches.keys()
            .then((keys) =>
                Promise.all(
                    keys
                        .filter((key) => key !== CACHE_VERSION)
                        .map((key) => caches.delete(key))
                )
            )
            .then(() => self.clients.claim())
    );
});

self.addEventListener('fetch', (event) => {
    const { request } = event;
    if (request.method !== 'GET') return;

    const url = new URL(request.url);
    if (url.origin !== self.location.origin) return;
    const lowerPath = url.pathname.toLowerCase();
    const isNoCache = NO_CACHE_PREFIXES.some((prefix) => lowerPath.startsWith(prefix));
    if (isNoCache) {
        if (request.mode === 'navigate') {
            event.respondWith(
                fetch(request).catch(() => caches.match(OFFLINE_URL))
            );
        }
        return;
    }

    if (request.mode === 'navigate') {
        event.respondWith(
            fetch(request)
                .then((response) => {
                    if (response && response.ok && response.type === 'basic') {
                        const copy = response.clone();
                        caches.open(CACHE_VERSION).then((cache) => cache.put(request, copy));
                    }
                    return response;
                })
                .catch(async () => {
                    const cached = await caches.match(request);
                    if (cached) return cached;
                    return caches.match(OFFLINE_URL);
                })
        );
        return;
    }

    if (LAZY_LOVE_ASSETS.has(lowerPath) || lowerPath.startsWith('/love/')) {
        event.respondWith(
            caches.match(request).then((cachedResponse) => {
                if (cachedResponse) return cachedResponse;
                return fetch(request).then((networkResponse) => {
                    if (networkResponse && networkResponse.ok && networkResponse.type === 'basic') {
                        const copy = networkResponse.clone();
                        caches.open(CACHE_VERSION).then((cache) => cache.put(request, copy));
                    }
                    return networkResponse;
                });
            })
        );
        return;
    }

    if (lowerPath.endsWith('.css') || lowerPath.endsWith('.js')) {
        event.respondWith(
            fetch(request)
                .then((networkResponse) => {
                    if (networkResponse && networkResponse.ok && networkResponse.type === 'basic') {
                        const copy = networkResponse.clone();
                        caches.open(CACHE_VERSION).then((cache) => cache.put(request, copy));
                    }
                    return networkResponse;
                })
                .catch(() => caches.match(request))
        );
        return;
    }

    event.respondWith(
        caches.match(request).then((cachedResponse) => {
            const fetchPromise = fetch(request)
                .then((networkResponse) => {
                    if (networkResponse && networkResponse.ok && networkResponse.type === 'basic') {
                        const copy = networkResponse.clone();
                        caches.open(CACHE_VERSION).then((cache) => cache.put(request, copy));
                    }
                    return networkResponse;
                })
                .catch(() => cachedResponse);

            return cachedResponse || fetchPromise;
        })
    );
});
