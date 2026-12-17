/* Shared UI helpers: DOM-ready queue, navigation menu, scroll reveal. */
(function (global) {
  'use strict';

  var FL = global.FL = global.FL || {};
  var ui = FL.ui = FL.ui || {};

  var isReady = false;
  var queue = [];

  function flush() {
    isReady = true;
    var pending = queue;
    queue = [];
    for (var i = 0; i < pending.length; i += 1) {
      pending[i]();
    }
  }

  /** Run fn once the DOM is ready; runs immediately when already ready. */
  ui.ready = function (fn) {
    if (typeof fn !== 'function') {
      return;
    }
    if (isReady) {
      fn();
      return;
    }
    queue.push(fn);
  };

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', flush);
  } else {
    flush();
  }

  function prefersReducedMotion() {
    return Boolean(global.matchMedia) && global.matchMedia('(prefers-reduced-motion: reduce)').matches;
  }

  /** Toggle the collapsed navigation panel on small viewports. */
  ui.initNav = function () {
    var toggle = document.getElementById('nav-toggle');
    var menu = document.getElementById('nav-menu');
    if (!toggle || !menu) {
      return;
    }

    function setOpen(open) {
      toggle.setAttribute('aria-expanded', open ? 'true' : 'false');
      menu.classList.toggle('is-open', open);
    }

    function isOpen() {
      return toggle.getAttribute('aria-expanded') === 'true';
    }

    toggle.addEventListener('click', function () {
      setOpen(!isOpen());
    });

    menu.addEventListener('click', function (event) {
      var target = event.target;
      var link = target && target.closest ? target.closest('a[href^="#"]') : null;
      if (link) {
        setOpen(false);
      }
    });

    document.addEventListener('keydown', function (event) {
      if (event.key === 'Escape' && isOpen()) {
        setOpen(false);
        toggle.focus();
      }
    });

    if (global.matchMedia) {
      var desktop = global.matchMedia('(min-width: 769px)');
      var onBreakpoint = function (event) {
        if (event.matches) {
          setOpen(false);
        }
      };
      if (desktop.addEventListener) {
        desktop.addEventListener('change', onBreakpoint);
      } else if (desktop.addListener) {
        desktop.addListener(onBreakpoint);
      }
    }
  };

  /** Fade [data-reveal] blocks in as they enter the viewport. */
  ui.initReveal = function () {
    var nodes = Array.prototype.slice.call(document.querySelectorAll('[data-reveal]'));
    if (!nodes.length) {
      return;
    }

    if (prefersReducedMotion() || !global.IntersectionObserver) {
      for (var i = 0; i < nodes.length; i += 1) {
        nodes[i].classList.add('is-visible');
      }
      return;
    }

    document.documentElement.classList.add('reveal-ready');

    // No negative bottom rootMargin and a zero threshold: a short block that
    // ends up flush with the viewport bottom (or a block taller than the
    // viewport) must still be revealed instead of staying invisible forever.
    var observer = new global.IntersectionObserver(function (entries) {
      for (var j = 0; j < entries.length; j += 1) {
        if (entries[j].isIntersecting) {
          entries[j].target.classList.add('is-visible');
          observer.unobserve(entries[j].target);
        }
      }
    }, { rootMargin: '0px', threshold: 0 });

    for (var k = 0; k < nodes.length; k += 1) {
      observer.observe(nodes[k]);
    }
  };

  /** #how: the eight steps as a tab list. A click or an arrow key selects a
      step, which shows its panel; the other panels stay hidden. */
  ui.initFlow = function () {
    var host = document.getElementById('how');
    if (!host) {
      return;
    }

    var tabs = Array.prototype.slice.call(host.querySelectorAll('[role="tab"]'));
    var panels = Array.prototype.slice.call(host.querySelectorAll('[role="tabpanel"]'));
    if (!tabs.length || tabs.length !== panels.length) {
      return;
    }

    function select(index, moveFocus) {
      var target = (index + tabs.length) % tabs.length;
      for (var i = 0; i < tabs.length; i += 1) {
        var active = i === target;
        tabs[i].setAttribute('aria-selected', active ? 'true' : 'false');
        tabs[i].setAttribute('tabindex', active ? '0' : '-1');
        panels[i].hidden = !active;
      }
      if (moveFocus) {
        tabs[target].focus();
      }
    }

    function onKeydown(index, event) {
      var key = event.key;
      var next = null;
      if (key === 'ArrowRight' || key === 'ArrowDown') {
        next = index + 1;
      } else if (key === 'ArrowLeft' || key === 'ArrowUp') {
        next = index - 1;
      } else if (key === 'Home') {
        next = 0;
      } else if (key === 'End') {
        next = tabs.length - 1;
      }
      if (next === null) {
        return;
      }
      event.preventDefault();
      select(next, true);
    }

    var selected = 0;
    for (var i = 0; i < tabs.length; i += 1) {
      if (tabs[i].getAttribute('aria-selected') === 'true') {
        selected = i;
      }
      bindIndex(i);
    }

    function bindIndex(index) {
      tabs[index].addEventListener('click', function () {
        select(index, false);
      });
      tabs[index].addEventListener('keydown', function (event) {
        onKeydown(index, event);
      });
    }

    select(selected, false);
  };

  /** #faq: the panels are native <details>, so they open without JS; the
      enhancement only mirrors the open state onto data-open for the styles. */
  ui.initFaq = function () {
    var host = document.getElementById('faq');
    if (!host) {
      return;
    }

    var items = Array.prototype.slice.call(host.querySelectorAll('details'));
    if (!items.length) {
      return;
    }

    function sync(item) {
      item.setAttribute('data-open', item.open ? 'true' : 'false');
    }

    host.classList.add('is-enhanced');
    for (var i = 0; i < items.length; i += 1) {
      sync(items[i]);
      items[i].addEventListener('toggle', function (event) {
        sync(event.currentTarget);
      });
    }
  };

  /** Mark the navigation link of the section currently in view. Only the
      anchors the menu already has are tracked. */
  ui.initScrollSpy = function () {
    var menu = document.getElementById('nav-menu');
    if (!menu) {
      return;
    }

    var links = Array.prototype.slice.call(menu.querySelectorAll('a[href^="#"]'));
    var targets = [];
    for (var i = 0; i < links.length; i += 1) {
      var href = links[i].getAttribute('href') || '';
      var section = href.length > 1 ? document.getElementById(href.slice(1)) : null;
      if (section) {
        targets.push({ link: links[i], section: section });
      }
    }
    if (!targets.length) {
      return;
    }

    targets.sort(function (a, b) {
      return a.section.offsetTop - b.section.offsetTop;
    });

    var pending = false;

    function update() {
      pending = false;
      var nav = document.getElementById('nav');
      var offset = nav && nav.offsetHeight ? nav.offsetHeight + 32 : 96;
      var current = null;
      for (var j = 0; j < targets.length; j += 1) {
        if (targets[j].section.getBoundingClientRect().top <= offset) {
          current = targets[j];
        }
      }
      for (var k = 0; k < targets.length; k += 1) {
        var active = targets[k] === current;
        targets[k].link.classList.toggle('is-active', active);
        if (active) {
          targets[k].link.setAttribute('aria-current', 'true');
        } else {
          targets[k].link.removeAttribute('aria-current');
        }
      }
    }

    function onScroll() {
      if (pending) {
        return;
      }
      pending = true;
      if (global.requestAnimationFrame) {
        global.requestAnimationFrame(update);
      } else {
        update();
      }
    }

    global.addEventListener('scroll', onScroll, { passive: true });
    global.addEventListener('resize', onScroll);
    update();
  };

  ui.ready(function () {
    ui.initNav();
    ui.initReveal();
    ui.initFlow();
    ui.initFaq();
    ui.initScrollSpy();
  });
}(globalThis));
