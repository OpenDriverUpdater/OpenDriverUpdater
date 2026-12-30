/* ═══════════════════════════════════════════════════════
   OpenDriverUpdater — Landing Page Scripts
   ═══════════════════════════════════════════════════════ */

(() => {
    'use strict';

    // ── Nav Scroll Effect ─────────────────────────────
    const nav = document.getElementById('nav');
    const root = document.documentElement;
    const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');
    const motionToggle = document.getElementById('reduce-motion');
    const motionLabel = document.getElementById('motion-preference');
    const shouldReduceMotion = () => reducedMotion.matches || root.hasAttribute('data-reduce-motion');

    const handleScroll = () => {
        nav.classList.toggle('nav--scrolled', window.scrollY > 60);
    };

    window.addEventListener('scroll', handleScroll, { passive: true });
    handleScroll();
    const measureNav = () => root.style.setProperty('--nav-height', `${nav.offsetHeight}px`);
    measureNav();
    if ('ResizeObserver' in window) new ResizeObserver(measureNav).observe(nav);
    else window.addEventListener('resize', measureNav);

    function updateMotionPreference() {
        const reduce = shouldReduceMotion();
        motionToggle.checked = reduce;
        motionToggle.disabled = reducedMotion.matches;
        if (reduce) {
            root.classList.remove('motion-pre', 'motion-ready');
            heroGlow?.style.removeProperty('transform');
        }
        renderSnowfall(root.dataset.theme === 'snow');
    }

    motionLabel.hidden = false;
    motionToggle.addEventListener('change', () => {
        root.toggleAttribute('data-reduce-motion', motionToggle.checked);
        try { localStorage.setItem('odu-reduce-motion', motionToggle.checked ? '1' : '0'); } catch {}
        updateMotionPreference();
    });
    reducedMotion.addEventListener('change', updateMotionPreference);

    // ── Admin-controlled site theme ──────────────────
    async function fetchSiteTheme() {
        try {
            const response = await fetch('/api/site-settings', { cache: 'no-store' });
            if (!response.ok) return;
            const data = await response.json();
            const themes = new Set(['midnight', 'snow', 'new-year', 'autumn', 'spring', 'summer']);
            if (themes.has(data.theme)) {
                document.documentElement.dataset.theme = data.theme;
                renderSnowfall(data.theme === 'snow');
            }
        } catch (err) {
            console.warn('Site theme could not be loaded:', err);
        }
    }

    function renderSnowfall(enabled) {
        let layer = document.querySelector('.snowfall');
        if (!enabled || shouldReduceMotion()) {
            layer?.remove();
            return;
        }
        if (layer) return;
        layer = document.createElement('div');
        layer.className = 'snowfall';
        layer.setAttribute('aria-hidden', 'true');
        const symbols = ['❄', '❅', '❆', '·'];
        for (let i = 0; i < 34; i += 1) {
            const flake = document.createElement('span');
            flake.className = 'snowflake';
            flake.textContent = symbols[i % symbols.length];
            flake.style.left = `${(i * 29) % 101}%`;
            flake.style.setProperty('--flake-size', `${10 + (i % 4) * 5}px`);
            flake.style.setProperty('--flake-duration', `${9 + (i % 8)}s`);
            flake.style.setProperty('--flake-delay', `${-(i % 13)}s`);
            flake.style.setProperty('--flake-drift', `${12 + (i % 5) * 8}px`);
            layer.appendChild(flake);
        }
        document.body.appendChild(layer);
    }

    // ── Reveal on Scroll ──────────────────────────────
    const revealElements = () => {
        const targets = document.querySelectorAll(
            '.feature-card, .opensource__card, .step, .safety__list li, .cli__feature, .trust-card'
        );

        targets.forEach(el => el.classList.add('reveal'));

        const observer = new IntersectionObserver(
            (entries) => {
                entries.forEach((entry) => {
                    if (entry.isIntersecting) {
                        entry.target.classList.add('revealed');
                        observer.unobserve(entry.target);
                    }
                });
            },
            { threshold: 0.12, rootMargin: '0px 0px -40px 0px' }
        );

        targets.forEach(el => observer.observe(el));
    };

    // ── Stagger Delay for Grid Items ──────────────────
    const addStagger = () => {
        const grids = [
            { selector: '.feature-card', parent: '.features__grid' },
            { selector: '.opensource__card', parent: '.opensource__grid' },
        ];

        grids.forEach(({ selector, parent }) => {
            const container = document.querySelector(parent);
            if (!container) return;
            const items = container.querySelectorAll(selector);
            items.forEach((item, i) => {
                item.style.transitionDelay = `${i * 0.08}s`;
            });
        });

        // Steps stagger
        document.querySelectorAll('.step').forEach((step, i) => {
            step.style.transitionDelay = `${i * 0.12}s`;
        });

        // Safety list stagger
        document.querySelectorAll('.safety__list li').forEach((li, i) => {
            li.classList.add('reveal');
            li.style.transitionDelay = `${i * 0.1}s`;
        });
    };

    // ── Parallax Glow ─────────────────────────────────
    const heroGlow = document.querySelector('.hero__glow');
    if (heroGlow) {
        window.addEventListener('mousemove', (e) => {
            if (shouldReduceMotion()) return;
            const x = (e.clientX / window.innerWidth - 0.5) * 30;
            const y = (e.clientY / window.innerHeight - 0.5) * 20;
            heroGlow.style.transform = `translateX(calc(-50% + ${x}px)) translateY(${y}px)`;
        }, { passive: true });
    }

    const RELEASES = 'https://github.com/OpenDriverUpdater/OpenDriverUpdater/releases';
    async function fetchLatestRelease() {
        const status = document.getElementById('release-status');
        status.textContent = 'Loading the latest release…';
        try {
            const resp = await fetch('/api/releases/latest', { headers: { Accept: 'application/json' } });
            if (!resp.ok) throw new Error(`Release API: ${resp.status}`);
            const data = await resp.json();
            if (typeof data.tag_name !== 'string' || !/^v[\w.-]+$/.test(data.tag_name)) {
                throw new Error('Invalid release tag');
            }
            const tag = data.tag_name;
            const date = new Date(data.published_at ?? '');
            const dateLabel = Number.isNaN(date.getTime()) ? '' : ` · ${date.toLocaleDateString('en-US', { dateStyle: 'medium', timeZone: 'UTC' })}`;
            status.textContent = `Latest release: ${tag}${dateLabel}`;

            const releasePage = document.getElementById('release-page');
            releasePage.href = `${RELEASES}/tag/${encodeURIComponent(tag)}`;
            releasePage.textContent = `View ${tag} on GitHub`;

            const notes = typeof data.release_notes === 'string' ? data.release_notes.trim() : '';
            const unsigned = /\bunsigned\b|imzasız/i.test(notes);
            const alpha = /\balpha\b|\balfa\b/i.test(tag) || /(?:unsigned|imzasız)[^.\n]{0,40}\b(?:alpha|alfa)\b/i.test(notes);
            const warning = document.getElementById('release-warning');
            warning.textContent = unsigned
                ? `This is an unsigned ${alpha ? 'alpha build' : 'build'}. Windows SmartScreen may show a warning.`
                : data.prerelease === true || alpha
                    ? 'This is a preview release. Check the release notes before installing.'
                    : 'Check the release notes for signing and verification details before installing.';
            warning.hidden = false;
            if (notes) {
                document.getElementById('release-notes').textContent = notes;
                document.getElementById('release-details').hidden = false;
            }

            const assets = Array.isArray(data.assets) ? data.assets : [];
            for (const [kind, suffix] of [['setup', 'setup.exe'], ['portable', 'portable.zip']]) {
                const file = `OpenDriverUpdater-${tag}-win-x64-${suffix}`;
                const url = `${RELEASES}/download/${encodeURIComponent(tag)}/${encodeURIComponent(file)}`;
                if (assets.some(asset => asset?.name === file && asset.browser_download_url === url)) {
                    const link = document.getElementById(`download-${kind}`);
                    link.href = url;
                    link.hidden = false;
                } else {
                    document.getElementById(`${kind}-unavailable`).hidden = false;
                }
            }
        } catch {
            status.textContent = 'Release details are unavailable. Browse releases on GitHub for downloads and signing information.';
        }
    }

    async function fetchAnnouncements() {
        try {
            const resp = await fetch('/api/announcements', { cache: 'no-store' });
            if (!resp.ok) return;
            const data = await resp.json();
            const announcement = data.announcements?.[0];
            const banner = document.getElementById('announcement-banner');
            if (!announcement || !banner) return;
            document.getElementById('announcement-title').textContent = announcement.title;
            document.getElementById('announcement-body').textContent = announcement.body;
            banner.classList.add('is-visible');
        } catch (err) {
            console.warn('Duyurular alınamadı:', err);
        }
    }

    async function fetchRepositoryPulse() {
        try {
            const response = await fetch('https://api.github.com/repos/OpenDriverUpdater/OpenDriverUpdater', {
                headers: { Accept: 'application/vnd.github+json' },
                cache: 'no-store',
            });
            if (!response.ok) return;
            const repo = await response.json();
            const set = (id, value) => {
                const element = document.getElementById(id);
                if (element && value !== undefined && value !== null) element.textContent = value;
            };
            set('repo-stars', Number(repo.stargazers_count || 0).toLocaleString('en-US'));
            set('repo-forks', Number(repo.forks_count || 0).toLocaleString('en-US'));
            set('repo-issues', Number(repo.open_issues_count || 0).toLocaleString('en-US'));
            set('repo-license', repo.license?.spdx_id || 'MIT');
            set('repo-language', repo.language || 'Open Source');
            if (repo.pushed_at) {
                set('repo-updated', `Updated ${new Date(repo.pushed_at).toLocaleDateString('en-US', { month: 'short', day: 'numeric' })}`);
            }
        } catch (err) {
            console.warn('GitHub repository bilgisi alınamadı:', err);
        }
    }

    // ── Init ──────────────────────────────────────────
    document.addEventListener('DOMContentLoaded', () => {
        updateMotionPreference();
        fetchSiteTheme();
        if (!shouldReduceMotion() && 'IntersectionObserver' in window) {
            addStagger();
            revealElements();
        }
        fetchLatestRelease();
        fetchAnnouncements();
        fetchRepositoryPulse();
    });
})();
