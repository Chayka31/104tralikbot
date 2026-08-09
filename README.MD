# 🚌 104 Bus Bot (`104tralikbot`)

> **«Када домой?»** и **«Када в город?»** — ответы на самые главные вопросы всех, кто ждёт 104-й в Белгороде.

[![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Docker](https://img.shields.io/badge/Docker-Ready-2496ED?logo=docker)](https://www.docker.com/)
[![Render](https://img.shields.io/badge/Render-Deployed-46E3B7?logo=render)](https://render.com/)
[![Home Assistant](https://img.shields.io/badge/Home%20Assistant-Addon-41BDF5?logo=homeassistant)](https://www.home-assistant.io/)

Простой, супербыстрый и неубиваемый Telegram-бот для просмотра актуального расписания 104-го маршрута (**Энергомаш ↔ ул. Мира**, Белгород). 

Не надо искать мятые бумажки с расписанием или листать картинки в галерее — нажал кнопку и сразу видишь, успеваешь ли ты на автобус.

---

## ✨ Фичи

* ⏱ **Умный отсчет времени:** Бот не просто пишет «17:10», а сразу считает: *«через 12 мин»*.
* 📅 **Будни / Выходные:** Автоматически определяет день недели и выдает правильный график.
* 🌙 **Ночной режим:** Если автобусы на сегодня всё — покажет первые утренние рейсы на завтра.
* ⚡ **.NET 8 Minimal API:** Оснащен веб-сервером для проходимости health-чеков на Render / Koyeb и работы 24/7.
* 🏠 **Home Assistant Ready:** Внутри есть `config.yaml` и `Dockerfile` для разворачивания как custom-аддона в HA.

---

## 🛠 Стек технологий

* **Язык:** C# (.NET 8.0)
* **API:** ASP.NET Core Minimal API + `Telegram.Bot` SDK
* **Контейнеризация:** Docker (Multi-stage build)
* **Хостинг:** Render.com / Home Assistant

---

## 🚀 Быстрый запуск локально

1. **Клонируй репозиторий:**
   ```bash
   git clone https://github.com/Chayka31/104tralikbot.git
   cd 104tralikbot/busbot