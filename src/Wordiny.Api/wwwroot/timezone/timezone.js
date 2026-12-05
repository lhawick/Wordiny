(() => {
    const confirmButton = document.getElementById("confirm");
    const error = document.getElementById("error");
    const app = window.Telegram?.WebApp;

    function showError(text) {
        error.textContent = text;
        error.hidden = false;
    }

    if (!app || app.platform === "unknown" || typeof app.sendData !== "function") {
        showError("Открой эту страницу кнопкой «Настроить местное время» в чате с ботом Telegram.");
        return;
    }

    app.ready();

    let timeZone;
    try {
        timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone;
        if (!timeZone) throw new Error("Time zone unavailable");

        const timeFormat = new Intl.DateTimeFormat("ru-RU", {
            timeZone, hour: "2-digit", minute: "2-digit", hourCycle: "h23"
        });
        const dateFormat = new Intl.DateTimeFormat("ru-RU", {
            timeZone, day: "numeric", month: "long", year: "numeric"
        });

        function updateClock() {
            const now = new Date();
            document.getElementById("time").textContent = timeFormat.format(now);
            document.getElementById("date").textContent = dateFormat.format(now);
        }

        updateClock();
        window.setInterval(updateClock, 1000);
        confirmButton.disabled = false;
    } catch {
        showError("Не удалось определить часовой пояс. Проверь настройки устройства и попробуй открыть окно заново.");
        return;
    }

    confirmButton.addEventListener("click", () => {
        confirmButton.disabled = true;
        error.hidden = true;
        try {
            // sendData delivers a service message to the bot and closes the Mini App.
            app.sendData(timeZone);
        } catch {
            showError("Не удалось отправить настройку. Попробуй ещё раз.");
            confirmButton.disabled = false;
        }
    });
})();
