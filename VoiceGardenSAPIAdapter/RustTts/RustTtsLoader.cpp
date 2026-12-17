#include "pch.h"
#include "RustTtsLoader.h"
#include <spdlog/spdlog.h>

namespace RustTts {

Loader& Loader::Instance() {
    static Loader instance;
    return instance;
}

Loader::Loader() = default;
Loader::~Loader() {
    if (m_hModule) {
        FreeLibrary(m_hModule);
        m_hModule = nullptr;
    }
}

template<typename T>
bool Loader::GetFunc(const char* name, T& funcPtr) {
    funcPtr = reinterpret_cast<T>(GetProcAddress(m_hModule, name));
    if (!funcPtr) {
        m_lastError = std::string("Failed to get function: ") + name;
        return false;
    }
    return true;
}

bool Loader::Initialize() {
    if (m_hModule) return true; // already loaded

    // Try multiple locations: exe directory, system paths
    // The Rust DLL may be named tts_wrapper.dll or rust_tts_wrapper.dll
    // depending on the build/source (local build vs NuGet package)
    const char* dllNames[] = {
        "tts_wrapper.dll",
        "rust_tts_wrapper.dll",
    };

    // Search alongside the adapter DLL itself
    wchar_t modulePath[MAX_PATH] = {};
    GetModuleFileNameW(GetModuleHandleW(L"VoiceGardenSAPIAdapter"), modulePath, MAX_PATH);
    std::filesystem::path dir = std::filesystem::path(modulePath).parent_path();

    // Try x64/x86 subdirs (MSI layout) then the same dir (flat layout)
    std::vector<std::filesystem::path> searchDirs = {
        dir,
        dir / "x64",
        dir / "x86",
    };

    for (const auto& searchDir : searchDirs) {
        for (const char* dllName : dllNames) {
            auto path = searchDir / dllName;
            if (std::filesystem::exists(path)) {
                // LOAD_WITH_ALTERED_SEARCH_PATH: the wrapper DLL has hard
                // imports (qwen3-tts / omnivoice / ggml engine runtimes since
                // rust-tts-wrapper 1.6.4) that sit BESIDE it in the payload —
                // plain LoadLibrary would search the host process's app dir
                // and PATH instead and fail with 126.
                m_hModule = LoadLibraryExW(path.wstring().c_str(), nullptr,
                                           LOAD_WITH_ALTERED_SEARCH_PATH);
                if (m_hModule) {
                    spdlog::info("RustTts: loaded {}", path.string());
                    break;
                } else {
                    spdlog::warn("RustTts: LoadLibraryEx failed for {} (GLE={})",
                                 path.string(), GetLastError());
                }
            }
        }
        if (m_hModule) break;
    }

    // Fallback to default search path
    if (!m_hModule) {
        for (const char* dllName : dllNames) {
            m_hModule = LoadLibraryA(dllName);
            if (m_hModule) {
                spdlog::info("RustTts: loaded {} from system path", dllName);
                break;
            }
        }
    }

    if (!m_hModule) {
        m_lastError = "tts_wrapper.dll not found";
        spdlog::info("RustTts: tts_wrapper.dll not found, using fallback engines");
        return false;
    }

    // Resolve all function pointers
    bool ok = true;
    ok &= GetFunc("tts_create", create);
    // Optional: only in v1.21+ — used for catalogued local models (phonon, pocket, etc.)
    GetFunc("tts_create_for_model", createForModel);
    ok &= GetFunc("tts_destroy", destroy);
    ok &= GetFunc("tts_speak", speak);
    ok &= GetFunc("tts_speak_ssml", speakSsml);
    ok &= GetFunc("tts_speak_sync", speakSync);
    ok &= GetFunc("tts_stop", stop);
    ok &= GetFunc("tts_set_voice", setVoice);
    ok &= GetFunc("tts_set_rate", setRate);
    ok &= GetFunc("tts_set_pitch", setPitch);
    ok &= GetFunc("tts_set_volume", setVolume);
    ok &= GetFunc("tts_set_on_audio", setOnAudio);
    ok &= GetFunc("tts_set_on_boundary", setOnBoundary);
    ok &= GetFunc("tts_set_on_mark", setOnMark);
    ok &= GetFunc("tts_set_on_viseme", setOnViseme);
    ok &= GetFunc("tts_set_on_start", setOnStart);
    ok &= GetFunc("tts_set_on_end", setOnEnd);
    ok &= GetFunc("tts_set_on_error", setOnError);
    ok &= GetFunc("tts_get_last_error", getLastError);

    if (!ok) {
        spdlog::warn("RustTts: failed to resolve all functions: {}", m_lastError);
        FreeLibrary(m_hModule);
        m_hModule = nullptr;
        return false;
    }

    // ABI canary (issue #15): GetProcAddress cannot distinguish the old
    // 4-arg tts_set_on_boundary (wrapper < 0.5.0, rust-tts-wrapper#31
    // consolidation) from the current 7-arg one — the symbol name is
    // identical, but the old calling convention leaves charOffset/charLen/
    // estimated in never-set registers. tts_set_on_mark only exists in
    // DLLs built with the consolidated callback ABI, so requiring it
    // refuses to load any DLL old enough to be wrong.
    spdlog::info("RustTts: all function pointers resolved (ABI canary: tts_set_on_mark present)");
    return true;
}

} // namespace RustTts
