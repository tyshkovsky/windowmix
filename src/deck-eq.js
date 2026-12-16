(() => {
    'use strict';
    const minimumGain = -12;
    const maximumGain = 12;
    const rampSeconds = .024;
    const filters = [
        ['lowshelf', 230, 1],
        ['peaking', 1100, .82],
        ['highshelf', 4300, 1]
    ];
    const byContext = new WeakMap();
    const graphs = new Set();
    const connectedMedia = new WeakMap();
    let mediaContext;
    let gains = [0, 0, 0];

    function input(context) {
        const existing = byContext.get(context);
        if (existing) return existing.nodes[0];
        const nodes = filters.map(([type, frequency, q], index) => {
            const filter = context.createBiquadFilter();
            filter.type = type;
            filter.frequency.value = frequency;
            filter.Q.value = q;
            filter.gain.value = gains[index];
            return filter;
        });
        nodes[0].connect(nodes[1]);
        nodes[1].connect(nodes[2]);
        nodes[2].connect(context.destination);
        const graph = { context, nodes };
        byContext.set(context, graph);
        graphs.add(graph);
        context.addEventListener('statechange', () => {
            if (context.state === 'closed') graphs.delete(graph);
        });
        return nodes[0];
    }

    function ramp(parameter, value, now) {
        if (typeof parameter.cancelAndHoldAtTime === 'function') {
            parameter.cancelAndHoldAtTime(now);
        } else {
            const current = parameter.value;
            parameter.cancelScheduledValues(now);
            parameter.setValueAtTime(current, now);
        }
        parameter.linearRampToValueAtTime(value, now + rampSeconds);
    }

    function setGains(low, mid, high) {
        const requested = [low, mid, high];
        if (!requested.every(Number.isFinite)) return false;
        const next = requested.map(gain => Math.max(minimumGain, Math.min(maximumGain, gain)));
        for (const { context, nodes } of graphs) {
            if (context.state === 'closed') continue;
            const now = context.currentTime;
            for (let index = 0; index < nodes.length; index++) {
                if (next[index] !== gains[index]) ramp(nodes[index].gain, next[index], now);
            }
        }
        gains = next;
        return true;
    }

    function isOwnedMedia(media) {
        if (!(media instanceof HTMLMediaElement) || media.mediaKeys || media.srcObject) return false;
        const source = media.currentSrc || media.src;
        if (!source) return false;
        const url = new URL(source, document.baseURI);
        if (url.protocol === 'https:' && url.origin === location.origin)
            return url.hostname.endsWith('.deck-audio.windowmix.invalid') && url.pathname === '/track';
        // The app's offline sound check constructs its own blob in its opaque-origin document.
        return url.protocol === 'blob:' && url.origin === location.origin &&
            (location.href === 'about:blank' || location.protocol === 'data:');
    }

    function playbackContext() {
        return mediaContext ??= new AudioContext({ latencyHint: 'interactive' });
    }

    async function connectMedia(media) {
        try {
            if (!isOwnedMedia(media)) return false;
            const context = playbackContext();
            // Until the user's gesture can run this context, keep the element's
            // existing direct route; attaching while suspended could mute it.
            if (context.state !== 'running') await context.resume();
            if (context.state !== 'running' || !isOwnedMedia(media)) return false;
            if (connectedMedia.has(media)) return true;
            const first = input(context);
            const source = context.createMediaElementSource(media);
            source.connect(first);
            connectedMedia.set(media, source);
            return true;
        } catch {
            return false;
        }
    }

    function getState() {
        return {
            gains: [...gains],
            active: [...graphs].filter(graph => graph.context.state !== 'closed')
                .map(graph => graph.nodes.map(node => node.gain.value))
        };
    }

    Object.defineProperty(window, 'WindowMixDeckEq', {
        value: Object.freeze({ input, connectMedia, setGains, getState, playbackContext })
    });
})();
