// Moderation panel behaviour. No inline scripts: the Content-Security-Policy forbids them.
(function () {
    "use strict";

    // Ask for confirmation before destructive actions (forms with data-confirm).
    document.querySelectorAll("form[data-confirm]").forEach(function (form) {
        form.addEventListener("submit", function (event) {
            if (!window.confirm(form.getAttribute("data-confirm"))) {
                event.preventDefault();
            }
        });
    });

    // Click on a thumbnail: show the photo full size in the modal.
    var modalElement = document.getElementById("imageModal");
    if (modalElement && window.bootstrap) {
        var modal = new window.bootstrap.Modal(modalElement);
        var largeImage = document.getElementById("largeImage");
        document.querySelectorAll("img[data-full-src]").forEach(function (img) {
            img.addEventListener("click", function () {
                largeImage.src = img.getAttribute("data-full-src");
                modal.show();
            });
        });
    }
})();
