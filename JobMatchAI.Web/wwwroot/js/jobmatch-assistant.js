const root = document.querySelector("[data-assistant]");

if (root) {
  const form = root.querySelector("[data-chat-form]");
  const clearForm = root.querySelector("[data-clear-form]");
  const input = form.elements.message;
  const send = root.querySelector("[data-send]");
  const log = root.querySelector("[data-messages]");
  const status = root.querySelector("[data-status]");
  const welcome = root.querySelector("[data-welcome]");
  const token = form.elements._token?.value ?? form.elements.__RequestVerificationToken?.value ?? "";
  const starters = [...root.querySelectorAll("[data-prompt]")];
  const retry = root.querySelector("[data-retry]");
  const connection = root.querySelector("[data-connection]");
  const cat = root.querySelector("[data-chat-cat]");
  const latest = root.querySelector("[data-latest-reply]");
  const ideas = root.querySelector("[data-assistant-ideas]");
  const compactScreen = globalThis.matchMedia?.("(max-width: 1050px)");
  if (ideas && compactScreen) {
    ideas.open = !compactScreen.matches;
    compactScreen.addEventListener("change", (event) => {
      ideas.open = !event.matches || root.classList.contains("jay44-tools-open");
    });
  }
  function setMood(mood) {
    if (!cat) return;
    cat.dataset.mood = mood;
    const phrase = cat.querySelector("[data-cat-phrase]");
    const lines = {
      idle: "Ask me more. I’m here to help!",
      typing: "Ready when you are.",
      thinking: "Thinking through your question…",
      happy: "Your answer is ready. You’ve got this!",
      concerned: "Let’s try that again. Your draft is safe.",
    };
    if (phrase) phrase.textContent = lines[mood];
  }
  const reducedMotion = () => globalThis.matchMedia?.("(prefers-reduced-motion: reduce)").matches;
  function scrollToReply(message, immediate = false) {
    if (!message) return;
    const top = message.getBoundingClientRect().top - log.getBoundingClientRect().top + log.scrollTop - 12;
    log.scrollTo({ top: Math.max(0, top), behavior: immediate || reducedMotion() ? "auto" : "smooth" });
  }
  function nearBottom() { return log.scrollHeight - log.scrollTop - log.clientHeight < 100; }
  const toggle = root.querySelector(".jay44-tool-toggle");
  toggle?.addEventListener("click", () => {
    const open = root.classList.toggle("jay44-tools-open");
    toggle.setAttribute("aria-expanded", String(open));
    if (ideas) ideas.open = true;
  });
  function closeTools() { root.classList.remove("jay44-tools-open"); toggle?.setAttribute("aria-expanded", "false"); }
  function resizeRoom() {
    const header = document.querySelector(".site-header");
    const top = Math.max(root.getBoundingClientRect().top, header?.getBoundingClientRect().bottom ?? 0, 0);
    const height = (window.visualViewport?.height ?? window.innerHeight) - top - 12;
    root.style.setProperty("--jay44-height", `${Math.max(300, height)}px`);
  }
  window.addEventListener("resize", resizeRoom);
  window.visualViewport?.addEventListener("resize", resizeRoom);
  resizeRoom();
  latest?.addEventListener("click", () => {
    const replies = log.querySelectorAll(".assistant-message--model");
    scrollToReply(replies[replies.length - 1]);
  });
  const errorMessages = {
    history_limit: "This session has reached its chat limit. Your history remains available. Sign out to begin a new session.",
    provider_unavailable:
      "The Gemini endpoint returned a server error. Wait a moment, then retry. Ask your administrator to check the C# app’s Gemini settings and server connection if it continues.",
    unexpected_redirect:
      "The Gemini request was redirected unexpectedly. Your administrator needs to check network or proxy settings.",
    invalid_response:
      "The endpoint returned an unexpected reply format. Ask your administrator to check the C# app’s Gemini settings and server connection.",
    empty_reply:
      "Gemini returned no usable answer text. Try a simpler question or ask your administrator to check the C# app’s Gemini settings and server connection.",
    reply_too_large:
      "The returned reply was too large. Ask for a shorter answer.",
    setup_needed:
      "Gemini setup is incomplete. Please contact your administrator.",
    access_denied:
      "Gemini access was denied. Your administrator needs to check the API key and permissions.",
    model_unavailable:
      "The configured Gemini model is unavailable. Your administrator needs to check the model ID.",
    quota_exceeded:
      "Gemini usage limits were reached. Wait before retrying; project quota or billing may need checking.",
    request_rejected:
      "Gemini rejected the request. Ask your administrator to check the key, model and configuration.",
    connection_failed:
      "The server could not reach Gemini. Check its internet connection and try again.",
    reply_limit:
      "The reply reached its output limit. Ask for a shorter answer or one part at a time.",
    reply_filtered:
      "Gemini could not complete this reply. Try rephrasing your question.",
  };
  let busy = false;
  let consent = root.dataset.consent === "true";
  let pending = null;

  function updateCounter() {
    root.querySelector("[data-counter]").textContent =
      `${[...input.value].length} / 2,000`;
    send.disabled = busy || input.disabled || !input.value.trim();
    if (input.style) {
      input.style.height = "auto";
      input.style.height = `${Math.min(88, Math.max(48, input.scrollHeight))}px`;
    }
  }

  function setBusy(value) {
    busy = value;
    send.disabled = value || input.disabled || !input.value.trim();
    input.readOnly = value;
    if (clearForm) clearForm.querySelector("button").disabled = value;
    starters.forEach((button) => {
      button.disabled = value;
    });
    send.textContent = value ? "Thinking…" : "Send ↑";
    log.setAttribute("aria-busy", String(value));
    if (value) setMood("thinking");
    status.dataset.state = value ? "busy" : "idle";
    if (retry) retry.hidden = true;
  }

  function formatReply(body) {
    const original = body.textContent;
    body.dataset.rawReply = original;
    const fragment = document.createDocumentFragment();
    for (const [index, line] of original.split("\n").entries()) {
      if (index) fragment.append(document.createTextNode("\n"));
      const heading = line.match(/^#{1,4}\s+(.+)$/);
      if (heading) {
        const strong = document.createElement("strong");
        strong.className = "jay33-reply-emphasis";
        strong.textContent = heading[1];
        fragment.append(strong);
        continue;
      }
      for (const [i, part] of line.replace(/^\s*[*-]\s+/, "• ").split(/\*\*([^*]+)\*\*/g).entries()) {
        if (i % 2) {
          const strong = document.createElement("strong");
          strong.className = "jay33-reply-emphasis";
          strong.textContent = part;
          fragment.append(strong);
        } else fragment.append(document.createTextNode(part));
      }
    }
    body.replaceChildren(fragment);
  }
  log.querySelectorAll(".assistant-message--model p").forEach(formatReply);
  function appendMessage(role, text) {
    welcome.hidden = true;
    const message = document.createElement("article");
    message.className = `assistant-message assistant-message--${role}`;
    const author = document.createElement("strong");
    author.textContent = role === "user" ? "You" : "Jay-Jay";
    const body = document.createElement("p");
    body.textContent = text;
    if (role === "model") formatReply(body);
    message.append(author, body);
    if (role === "model" && globalThis.navigator?.clipboard?.writeText) {
      const copy = document.createElement("button");
      copy.type = "button";
      copy.className = "assistant-copy";
      copy.dataset.copyReply = "";
      copy.textContent = "Copy reply";
      message.append(copy);
    }
    log.append(message);
    return message;
  }

  async function request(method, body) {
    const controller = globalThis.AbortController
      ? new AbortController()
      : null;
    const timeout = controller
      ? setTimeout(() => controller.abort(), 60000)
      : null;
    try {
      const response = await fetch(root.dataset.sendUrl, {
        method,
        credentials: "same-origin",
        headers: {
          Accept: "application/json",
          "Content-Type": "application/json",
          "X-CSRF-TOKEN": token,
        },
        body: JSON.stringify(body),
        ...(controller ? { signal: controller.signal } : {}),
      });
      if (response.status === 401 || response.status === 419) {
        throw new Error(
          "Your session has expired. Refresh this page and sign in again.",
        );
      }
      if (response.status === 409) {
        throw new Error("This chat session has reached its limit. Sign out and sign in to begin a new session.");
      }
      if (response.status === 429) {
        throw new Error("Please wait a minute before sending another message.");
      }
      if (!response.ok) {
        if (response.status === 503) {
          const failure = await response.json?.().catch(() => ({}));
          const failureCode = failure?.error_code ?? failure?.code;
          if (Object.hasOwn(errorMessages, failureCode)) {
            throw new Error(errorMessages[failureCode]);
          }
        }
        throw new Error(
          response.status === 422
            ? "Check your message and consent before sending."
            : "The assistant is unavailable right now. Your message is still here so you can try again.",
        );
      }
      return await response.json();
    } catch (error) {
      if (error.name === "AbortError")
        throw new Error(
          "The request timed out. Your draft is safe. Wait a moment before retrying.",
        );
      throw error;
    } finally {
      if (timeout !== null) clearTimeout(timeout);
    }
  }

  input.addEventListener("input", () => {
    updateCounter();
    if (!busy) setMood(input.value.trim() ? "typing" : "idle");
  });
  input.addEventListener("keydown", (event) => {
    if (
      event.key !== "Enter" ||
      event.shiftKey ||
      event.ctrlKey ||
      event.metaKey ||
      event.altKey ||
      event.isComposing ||
      event.keyCode === 229
    )
      return;
    event.preventDefault();
    if (!busy && !input.disabled && input.value.trim()) form.requestSubmit();
  });
  retry?.addEventListener("click", () => form.requestSubmit());
  const clipboard = globalThis.navigator?.clipboard;
  if (clipboard?.writeText) {
    log.querySelectorAll("[data-copy-reply]").forEach((button) => {
      button.hidden = false;
    });
    log.addEventListener("click", async (event) => {
      const button = event.target.closest("[data-copy-reply]");
      if (!button || !log.contains(button)) return;
      try {
        await clipboard.writeText(
          button.closest(".assistant-message").querySelector("p").dataset.rawReply ?? button.closest(".assistant-message").querySelector("p").textContent,
        );
        status.textContent = "Reply copied.";
      } catch {
        status.textContent =
          "Copy was not available. Select the reply text to copy it manually.";
      }
    });
  }
  starters.forEach((button) =>
    button.addEventListener("click", () => {
      if (busy || input.disabled) return;
      input.value = button.dataset.prompt;
      updateCounter();
      setMood("typing");
      closeTools();
      input.focus({ preventScroll: true });
    }),
  );

  form.addEventListener("submit", async (event) => {
    event.preventDefault();
    if (busy || input.disabled) return;
    const message = input.value.trim();
    if (!message) {
      input.focus();
      return;
    }
    if (!consent && !window.confirm("Use Jay-Jay with Google Gemini? Your message and recent chat history will be sent to Google for AI replies during this session. Do not include passwords or personal identifiers. Select OK to continue or Cancel to keep your draft.")) return;
    if (pending) pending.remove();
    pending = appendMessage("user", message);
    pending.dataset.pending = "true";
    root.classList.add("jay37-active");
    const thinking = appendMessage("model", "Thinking through your question…");
    thinking.classList.add("jay37-thinking");
    thinking.querySelector("[data-copy-reply]")?.remove();
    if (compactScreen?.matches && ideas) ideas.open = false;
    closeTools();
    setBusy(true);
    status.textContent = "Jay-Jay is thinking…";
    requestAnimationFrame(() => { log.scrollTop = log.scrollHeight; });
    try {
      const data = await request("POST", { message, consent: "1" });
      if (typeof data.reply !== "string")
        throw new Error(
          "The reply could not be read. Please refresh the conversation.",
        );
      consent = true;
      const following = nearBottom();
      delete pending.dataset.pending;
      pending = null;
      thinking.remove();
      const reply = appendMessage("model", data.reply);
      if (latest) latest.hidden = nearBottom();
      if (following) requestAnimationFrame(() => scrollToReply(reply));
      setMood("happy");
      input.value = "";
      updateCounter();
      status.textContent = "";
      if (connection) connection.textContent = "Connected to Gemini";
    } catch (error) {
      thinking.remove();
      if (pending) pending.dataset.pending = "failed";
      setMood("concerned");
      status.textContent =
        error.message || "Unable to connect. Please try again.";
    } finally {
      setBusy(false);
      if (input.value.trim()) {
        status.dataset.state = "error";
        if (retry) retry.hidden = false;
        if (connection) connection.textContent = "Connection needs attention";
      }
      input.focus({ preventScroll: true });
    }
  });

  clearForm?.addEventListener("submit", async (event) => {
    event.preventDefault();
    if (busy) return;
    const wasDisabled = input.disabled;
    setBusy(true);
    try {
      await request("DELETE", {});
      log
        .querySelectorAll(".assistant-message")
        .forEach((message) => message.remove());
      welcome.hidden = false;
      pending = null;
      root.classList.remove("jay37-active");
      status.textContent =
        "New chat started. Previous messages were cleared from this app.";
      if (connection)
        connection.textContent = wasDisabled
          ? "Setup needed"
          : "Configured for Gemini";
      input.value = "";
      consent = false;
      updateCounter();
      setMood("idle");
      if (latest) latest.hidden = true;
    } catch (error) {
      status.textContent =
        error.message || "Unable to clear the conversation. Please try again.";
    } finally {
      setBusy(false);
      if (wasDisabled) {
        send.disabled = true;
        starters.forEach((button) => {
          button.disabled = true;
        });
      } else input.focus();
    }
  });

  updateCounter();
  const savedReplies = log.querySelectorAll(".assistant-message--model");
  if (log.querySelector(".assistant-message")) { welcome.hidden = true; root.classList.add("jay37-active"); }
  if (latest && savedReplies.length) latest.hidden = true;
  log.addEventListener("scroll", () => { if (latest) latest.hidden = nearBottom() || !log.querySelector(".assistant-message--model"); }, {passive:true});
  requestAnimationFrame(() => { resizeRoom(); log.scrollTop = log.scrollHeight; });
}
