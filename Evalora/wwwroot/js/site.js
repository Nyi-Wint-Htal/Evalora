// Evalora progressive enhancement: subtle reveal motion and navigation state.
(() => {
    "use strict";

    const prefersReducedMotion = window.matchMedia &&
        window.matchMedia("(prefers-reduced-motion: reduce)").matches;

    if (!prefersReducedMotion && "IntersectionObserver" in window) {
        const targets = document.querySelectorAll(
            ".ev-page-header, .ev-section, .dashboard-stat, .feature-card, " +
            ".dashboard-card, .teacher-assessment-item, .ev-admin-welcome"
        );

        if (targets.length) {
            document.documentElement.classList.add("ev-motion-ready");
            const observer = new IntersectionObserver((entries, currentObserver) => {
                entries.forEach((entry) => {
                    if (entry.isIntersecting) {
                        entry.target.classList.add("ev-visible");
                        currentObserver.unobserve(entry.target);
                    }
                });
            }, { threshold: 0.08, rootMargin: "0px 0px -24px 0px" });

            targets.forEach((element) => {
                element.classList.add("ev-reveal");
                observer.observe(element);
            });
        }
    }

    const currentPath = window.location.pathname.replace(/\/+$/, "").toLowerCase();
    document.querySelectorAll(".navbar .nav-link").forEach((link) => {
        try {
            const linkPath = new URL(link.href, window.location.origin)
                .pathname.replace(/\/+$/, "").toLowerCase();
            if (linkPath && linkPath === currentPath) {
                link.classList.add("active");
                link.setAttribute("aria-current", "page");
            }
        } catch (_) { /* Ignore malformed or non-navigation links. */ }
    });

    const navbar = document.querySelector(".navbar");
    if (navbar) {
        const updateHeader = () => navbar.classList.toggle("ev-scrolled", window.scrollY > 8);
        updateHeader();
        window.addEventListener("scroll", updateHeader, { passive: true });
    }
})();
