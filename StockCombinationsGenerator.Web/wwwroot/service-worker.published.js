self.importScripts('./service-worker-assets.js');

const cacheNamePrefix = 'stock-combinations-generator-cache-';
const offlineAssetsInclude = [
    /\.dll$/,
    /\.pdb$/,
    /\.wasm$/,
    /\.html$/,
    /\.js$/,
    /\.json$/,
    /\.css$/,
    /\.png$/,
    /\.svg$/,
    /\.ico$/,
    /\.blat$/,
    /\.dat$/
];

const offlineAssetsExclude = [
    /^service-worker\.js$/,
    /^service-worker\.published\.js$/
];

const assets = self.assetsManifest.assets
    .filter(asset => offlineAssetsInclude.some(pattern => pattern.test(asset.url)))
    .filter(asset => !offlineAssetsExclude.some(pattern => pattern.test(asset.url)));

const cacheName = `${cacheNamePrefix}${self.assetsManifest.version}`;

self.addEventListener('install', event => {
    event.waitUntil(onInstall(event));
});

self.addEventListener('activate', event => {
    event.waitUntil(onActivate(event));
});

self.addEventListener('fetch', event => {
    event.respondWith(onFetch(event));
});

async function onInstall() {
    const cache = await caches.open(cacheName);
    await cache.addAll(assets.map(asset => new Request(asset.url, { integrity: asset.hash, cache: 'no-cache' })));
    await self.skipWaiting();
}

async function onActivate() {
    const cacheKeys = await caches.keys();
    await Promise.all(cacheKeys
        .filter(key => key.startsWith(cacheNamePrefix) && key !== cacheName)
        .map(key => caches.delete(key)));

    await self.clients.claim();
}

async function onFetch(event) {
    if (event.request.method !== 'GET') {
        return fetch(event.request);
    }

    const shouldServeIndexHtml = event.request.mode === 'navigate';
    const request = shouldServeIndexHtml ? 'index.html' : event.request;
    const cache = await caches.open(cacheName);
    const cachedResponse = await cache.match(request);

    return cachedResponse || fetch(event.request);
}
