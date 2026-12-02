// Client-side pagination for every table in the app.
//
// - Applies to every <table class="table"> with more rows than the smallest page size, and to every table marked
//   data-paging="always" however few rows it has.
// - Opt out with data-paging="off" (tables that are already paged by the server, printed documents).
// - Rows marked data-pin (e.g. report total rows) stay visible on every page.
// - Rows are only hidden, never removed: inputs in hidden rows are still posted with their form,
//   and printing shows every row (see site.css).
(function () {
    "use strict";

    var SIZES = [10, 25, 50, 0];          // 0 = all rows
    var DEFAULT_SIZE = 10;
    var texts = document.body.dataset;    // localized labels, rendered by _Layout

    function format(template, values) {
        return (template || "").replace(/\{(\d+)\}/g, function (_, i) { return values[+i]; });
    }

    function pageItem(label, page, disabled, active, onGo) {
        var li = document.createElement("li");
        li.className = "page-item" + (disabled ? " disabled" : "") + (active ? " active" : "");
        var a = document.createElement("a");
        a.className = "page-link";
        a.href = "#";
        a.textContent = label;
        a.addEventListener("click", function (e) {
            e.preventDefault();
            if (!disabled && !active) onGo(page);
        });
        li.appendChild(a);
        return li;
    }

    function paginate(table, index) {
        var body = table.tBodies[0];
        if (!body) return;
        var rows = Array.prototype.filter.call(body.rows, function (r) { return !r.hasAttribute("data-pin"); });
        // A table that fits on one page gets no pager, unless it asks for one with data-paging="always" (the main
        // lists, so the rows-per-page choice is always there). A lone "no results" row (one cell spanning the table) never does.
        var always = table.getAttribute("data-paging") === "always";
        var onlyEmptyRow = rows.length === 1 && rows[0].cells.length === 1 && rows[0].cells[0].colSpan > 1;
        if (rows.length === 0 || onlyEmptyRow || (!always && rows.length <= SIZES[0])) return;

        var key = "pg:" + location.pathname + ":" + index;
        var size = parseInt(sessionStorage.getItem(key + ":size"), 10);
        if (SIZES.indexOf(size) < 0) size = DEFAULT_SIZE;
        var page = 1;

        // Pager bar, placed after the table's scroll wrapper so it does not scroll sideways with wide grids
        var bar = document.createElement("div");
        bar.className = "table-pager d-flex flex-wrap align-items-center gap-2 px-3 py-2 border-top";
        var info = document.createElement("span");
        info.className = "text-muted small";
        var sizeLabel = document.createElement("label");
        sizeLabel.className = "small text-muted ms-auto d-flex align-items-center gap-1";
        sizeLabel.textContent = texts.pgPerPage || "Rows per page";
        var select = document.createElement("select");
        select.className = "form-select form-select-sm w-auto";
        SIZES.forEach(function (s) {
            var o = document.createElement("option");
            o.value = s;
            o.textContent = s === 0 ? (texts.pgAll || "All") : s;
            if (s === size) o.selected = true;
            select.appendChild(o);
        });
        sizeLabel.appendChild(select);
        var nav = document.createElement("ul");
        nav.className = "pagination pagination-sm mb-0";
        bar.appendChild(info);
        bar.appendChild(sizeLabel);
        bar.appendChild(nav);

        var anchor = table.closest(".table-responsive") || table;
        anchor.parentNode.insertBefore(bar, anchor.nextSibling);

        function render() {
            var pages = size === 0 ? 1 : Math.ceil(rows.length / size);
            page = Math.min(Math.max(page, 1), pages);
            var from = size === 0 ? 0 : (page - 1) * size;
            var to = size === 0 ? rows.length : Math.min(from + size, rows.length);

            rows.forEach(function (r, i) { r.classList.toggle("pg-hidden", i < from || i >= to); });
            info.textContent = format(texts.pgShowing || "{0}-{1} / {2}", [from + 1, to, rows.length]);

            nav.innerHTML = "";
            nav.style.display = pages > 1 ? "" : "none";
            if (pages <= 1) return;
            var go = function (p) { page = p; render(); };
            nav.appendChild(pageItem("«", page - 1, page <= 1, false, go));
            var first = Math.max(1, page - 2), last = Math.min(pages, page + 2);
            if (first > 1) {
                nav.appendChild(pageItem("1", 1, false, false, go));
                if (first > 2) nav.appendChild(pageItem("…", 0, true, false, go));
            }
            for (var p = first; p <= last; p++) nav.appendChild(pageItem(String(p), p, false, p === page, go));
            if (last < pages) {
                if (last < pages - 1) nav.appendChild(pageItem("…", 0, true, false, go));
                nav.appendChild(pageItem(String(pages), pages, false, false, go));
            }
            nav.appendChild(pageItem("»", page + 1, page >= pages, false, go));
        }

        select.addEventListener("change", function () {
            size = parseInt(select.value, 10);
            sessionStorage.setItem(key + ":size", size);
            page = 1;
            render();
        });

        // A form error inside a hidden row (e.g. an invalid grid cell) must be reachable: jump to its page
        table.addEventListener("invalid", function (e) {
            var row = e.target.closest("tr");
            var i = rows.indexOf(row);
            if (i >= 0 && row.classList.contains("pg-hidden") && size > 0) {
                page = Math.floor(i / size) + 1;
                render();
            }
        }, true);

        render();
    }

    document.addEventListener("DOMContentLoaded", function () {
        document.querySelectorAll("table.table:not([data-paging='off'])").forEach(paginate);
    });
})();
