(function () {
  "use strict";

  var doc = document;
  var header = doc.querySelector(".site-header");
  var navToggle = doc.querySelector(".nav-toggle");
  var nav = doc.getElementById("site-nav");

  /* Header shadow on scroll ------------------------------------------------ */
  function updateHeader() {
    if (!header) return;
    header.classList.toggle("is-scrolled", window.scrollY > 8);
  }
  updateHeader();
  window.addEventListener("scroll", updateHeader, { passive: true });

  /* Mobile navigation ------------------------------------------------------ */
  function closeNav() {
    if (!nav || !navToggle) return;
    nav.classList.remove("open");
    navToggle.setAttribute("aria-expanded", "false");
    navToggle.setAttribute("aria-label", "展开导航菜单");
  }

  if (nav && navToggle) {
    navToggle.addEventListener("click", function () {
      var open = !nav.classList.contains("open");
      nav.classList.toggle("open", open);
      navToggle.setAttribute("aria-expanded", String(open));
      navToggle.setAttribute("aria-label", open ? "收起导航菜单" : "展开导航菜单");
    });

    nav.addEventListener("click", function (event) {
      if (event.target.closest("a")) closeNav();
    });

    doc.addEventListener("click", function (event) {
      if (!nav.classList.contains("open")) return;
      if (nav.contains(event.target) || navToggle.contains(event.target)) return;
      closeNav();
    });

    doc.addEventListener("keydown", function (event) {
      if (event.key === "Escape" && nav.classList.contains("open")) {
        closeNav();
        navToggle.focus();
      }
    });

    window.addEventListener("resize", function () {
      if (window.innerWidth > 860) closeNav();
    });
  }

  /* Screenshot lightbox ----------------------------------------------------- */
  var lightbox = doc.getElementById("lightbox");
  var lightboxImg = doc.getElementById("lightbox-img");
  var lightboxCaption = doc.getElementById("lightbox-caption");
  var lightboxClose = lightbox ? lightbox.querySelector(".lightbox-close") : null;
  var lastTrigger = null;

  if (lightbox && lightboxImg && lightboxCaption) {
    doc.querySelectorAll(".shot-link").forEach(function (link) {
      link.setAttribute("role", "button");

      link.addEventListener("click", function (event) {
        event.preventDefault();
        var href = link.getAttribute("href");
        var img = link.querySelector("img");
        if (!href || !img) return;

        lastTrigger = link;
        lightboxImg.setAttribute("src", href);
        lightboxImg.alt = img.alt || "";
        lightboxCaption.textContent = link.dataset.caption || img.alt || "";

        if (typeof lightbox.showModal === "function") {
          lightbox.showModal();
        } else {
          lightbox.setAttribute("open", "");
        }
      });
    });

    function closeLightbox() {
      if (typeof lightbox.close === "function") {
        lightbox.close();
      } else {
        lightbox.removeAttribute("open");
      }
    }

    if (lightboxClose) lightboxClose.addEventListener("click", closeLightbox);

    /* Native dialog closes on Escape; also handle the fallback and backdrop. */
    lightbox.addEventListener("click", function (event) {
      if (event.target === lightbox) closeLightbox();
    });

    lightbox.addEventListener("keydown", function (event) {
      if (event.key === "Escape") {
        event.preventDefault();
        closeLightbox();
      }
    });

    lightbox.addEventListener("close", function () {
      lightboxImg.removeAttribute("src");
      lightboxImg.alt = "";
      lightboxCaption.textContent = "";
      if (lastTrigger) {
        lastTrigger.focus();
        lastTrigger = null;
      }
    });
  }

  /* Gentle reveal-on-scroll for cards and sections -------------------------- */
  var reduceMotion =
    window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches;

  if (!reduceMotion && "IntersectionObserver" in window) {
    var targets = doc.querySelectorAll(
      ".skin-card, .feature-card, .shot, .step, .hotkeys-card, .faq-grid details, .dl-card"
    );

    targets.forEach(function (el) {
      el.classList.add("reveal");
    });

    var observer = new IntersectionObserver(
      function (entries) {
        entries.forEach(function (entry) {
          if (!entry.isIntersecting) return;
          entry.target.classList.add("is-visible");
          observer.unobserve(entry.target);
        });
      },
      { rootMargin: "0px 0px -8% 0px", threshold: 0.06 }
    );

    targets.forEach(function (el) {
      observer.observe(el);
    });
  }
})();
