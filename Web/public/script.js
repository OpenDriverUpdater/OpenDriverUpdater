/* ═══════════════════════════════════════════════════════
   OpenDriverUpdater — Landing Page Scripts
   ═══════════════════════════════════════════════════════ */

(() => {
    'use strict';

    // ── Nav Scroll Effect ─────────────────────────────
    const nav = document.getElementById('nav');
    let lastScroll = 0;

    const handleScroll = () => {
        const y = window.scrollY;
        nav.classList.toggle('nav--scrolled', y > 60);
        lastScroll = y;
    };

    window.addEventListener('scroll', handleScroll, { passive: true });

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
        if (!enabled) {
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

    // ── Smooth Scroll for Anchor Links ────────────────
    document.querySelectorAll('a[href^="#"]').forEach(anchor => {
        anchor.addEventListener('click', (e) => {
            const href = anchor.getAttribute('href');
            if (href === '#' || !href.startsWith('#')) return;
            
            const target = document.querySelector(href);
            if (!target) return;
            e.preventDefault();
            target.scrollIntoView({ behavior: 'smooth', block: 'start' });
        });
    });

    // ── Parallax Glow ─────────────────────────────────
    const heroGlow = document.querySelector('.hero__glow');
    if (heroGlow) {
        window.addEventListener('mousemove', (e) => {
            const x = (e.clientX / window.innerWidth - 0.5) * 30;
            const y = (e.clientY / window.innerHeight - 0.5) * 20;
            heroGlow.style.transform = `translateX(calc(-50% + ${x}px)) translateY(${y}px)`;
        }, { passive: true });
    }

    // ── Trust Card Counter Animation ──────────────────
    const animateCounter = () => {
        const scoreEl = document.querySelector('.trust-card__score');
        if (!scoreEl || scoreEl.dataset.animated) return;

        const observer = new IntersectionObserver((entries) => {
            entries.forEach(entry => {
                if (entry.isIntersecting) {
                    scoreEl.dataset.animated = 'true';
                    let current = 0;
                    const target = 55;
                    const step = target / 40;
                    const valueNode = document.createTextNode('0');
                    const suffix = document.createElement('span');
                    suffix.className = 'trust-card__max';
                    suffix.textContent = '/55';
                    scoreEl.replaceChildren(valueNode, suffix);
                    const interval = setInterval(() => {
                        current += step;
                        if (current >= target) {
                            current = target;
                            clearInterval(interval);
                        }
                        valueNode.nodeValue = `${Math.round(current)}`;
                    }, 25);
                    observer.unobserve(entry.target);
                }
            });
        }, { threshold: 0.5 });

        observer.observe(scoreEl);
    };

    // ── GitHub API: En son sürüm bilgisini çek ─────────
    const GITHUB_REPO = 'OpenDriverUpdater/OpenDriverUpdater';
    const GITHUB_API = '/api/releases/latest';

    async function fetchLatestRelease() {
        try {
            const resp = await fetch(GITHUB_API, {
                headers: { Accept: 'application/vnd.github+json' },
                cache: 'no-cache',
            });
            if (!resp.ok) throw new Error(`GitHub API: ${resp.status}`);
            const data = await resp.json();

            const tagName = document.getElementById('release-tag');
            const releaseNotes = document.getElementById('release-notes');
            const releaseDate = document.getElementById('release-date');
            const downloadLink = document.getElementById('download-link');

            if (tagName) tagName.textContent = data.tag_name || 'v?';
            if (releaseNotes && data.body) {
                releaseNotes.textContent = data.body.slice(0, 200);
                releaseNotes.title = data.body;
            }
            if (releaseDate && data.published_at) {
                releaseDate.textContent = new Date(data.published_at).toLocaleDateString('tr-TR');
            }
            if (downloadLink) {
                const asset = data.assets?.find(a => a.name?.endsWith('.exe')) || data.assets?.[0];
                if (asset) downloadLink.href = asset.browser_download_url;
                else downloadLink.href = data.html_url;
            }
        } catch (err) {
            console.warn('GitHub release bilgisi alınamadı:', err);
            // Başarısız olsa da sayfa bozulmasın; statik linkler kalır.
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
        fetchSiteTheme();
        addStagger();
        revealElements();
        animateCounter();
        fetchLatestRelease();
        fetchAnnouncements();
        fetchRepositoryPulse();
    });
})();
