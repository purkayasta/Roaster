// Heading icons come from a CDN (see stylesheets/extra.css).
// If it can't be reached, switch the icons to a plain text bullet.
(function () {
  var probe = new Image();
  probe.onerror = function () {
    document.documentElement.classList.add("no-cdn-icons");
  };
  probe.src = "https://cdn.jsdelivr.net/npm/lucide-static@0.469.0/icons/info.svg";
})();
