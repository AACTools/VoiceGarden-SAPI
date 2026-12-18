// TTSEngine.cpp: CTTSEngine 的实现

#include "pch.h"
#include "TTSEngine.h"
#include "NetUtils.h"
#include "SpeechServiceConstants.h"
#include <VersionHelpers.h>
#include "RegKey.h"
#include "wrappers.h"
#include <mutex>
#include <filesystem>

// CTTSEngine

// GetTickCount() is deprecated and can overflow every 49 days.
// But GetTickCount64() isn't supported on XP,
// and we are only using the ticks to calculate intervals by subtracting two ticks,
// so overflowing does not matter, and we use this to disable the warning
static inline DWORD _GetTickCount()
{
#pragma warning (disable: 28159)
    return GetTickCount();
#pragma warning (default: 28159)
}

static std::wstring TrimWhitespace(const std::wstring& text)
{
    size_t start = text.find_first_not_of(L" \t\r\n");
    if (start == std::wstring::npos)
        return {};
    size_t end = text.find_last_not_of(L" \t\r\n");
    return text.substr(start, end - start + 1);
}

static std::wstring ExtractSherpaPlainText(const SPVTEXTFRAG* pTextFragList)
{
    std::wstring out;
    for (auto pTextFrag = pTextFragList; pTextFrag; pTextFrag = pTextFrag->pNext)
    {
        if (!pTextFrag->pTextStart || pTextFrag->ulTextLen == 0)
            continue;

        switch (pTextFrag->State.eAction)
        {
        case SPVA_Speak:
        case SPVA_SpellOut:
        case SPVA_Pronounce:
            if (!out.empty() && !iswspace(out.back()))
                out.push_back(L' ');
            out.append(pTextFrag->pTextStart, pTextFrag->ulTextLen);
            break;
        default:
            break;
        }
    }
    return TrimWhitespace(out);
}

std::wstring CTTSEngine::ExtractSherpaPlainTextWithMap(const SPVTEXTFRAG* pTextFragList)
{
    std::wstring out;
    m_plainToSapiMap.clear();
    m_plainToSapiMap.reserve(256);

    for (auto pTextFrag = pTextFragList; pTextFrag; pTextFrag = pTextFrag->pNext)
    {
        if (!pTextFrag->pTextStart || pTextFrag->ulTextLen == 0)
            continue;

        if (pTextFrag->State.eAction == SPVA_Speak ||
            pTextFrag->State.eAction == SPVA_SpellOut ||
            pTextFrag->State.eAction == SPVA_Pronounce)
        {
            // Add space between fragments if needed
            if (!out.empty() && !iswspace(out.back()))
            {
                out.push_back(L' ');
                // Map the space to the previous fragment's end position in SAPI source
                m_plainToSapiMap.push_back(
                    m_plainToSapiMap.empty() ? 0 : m_plainToSapiMap.back());
            }

            // Append text and build mapping
            ULONG sapiSrcOffset = pTextFrag->ulTextSrcOffset;
            for (ULONG i = 0; i < pTextFrag->ulTextLen; i++)
            {
                out.push_back(pTextFrag->pTextStart[i]);
                m_plainToSapiMap.push_back(sapiSrcOffset + i);
            }
        }
    }

    // Trim trailing whitespace from text and map
    while (!out.empty() && iswspace(out.back()))
    {
        out.pop_back();
        if (!m_plainToSapiMap.empty())
            m_plainToSapiMap.pop_back();
    }

    return out;
}

ULONG CTTSEngine::TranslateOffset(ULONG plainOffset) const
{
    if (m_plainToSapiMap.empty())
        return plainOffset; // No mapping — identity
    if (plainOffset >= m_plainToSapiMap.size())
        return m_plainToSapiMap.back() + 1; // Beyond end — point to end of text
    return m_plainToSapiMap[plainOffset];
}

// ISpObjectWithToken Implementation

// Initializes this instance of CTTSEngine to use the voice specified in registry
STDMETHODIMP CTTSEngine::SetObjectToken(ISpObjectToken* pToken) noexcept
{
    ScopeTracer tracer("TTS init: begin", "TTS init: end");
    LogInfo("TTS init: SetObjectToken invoked");
    try
    {
        if (SP_IS_BAD_INTERFACE_PTR(pToken))
            return E_POINTER;
        // SpGenericSetObjectToken can re-enter token resolution and stall when using
        // virtual TokenEnum-backed tokens. Keep a direct reference instead.
        m_cpToken = pToken;
        LogInfo("TTS init: SpGenericSetObjectToken completed");

        LogInfo("TTS init: InitVoice starting");
        InitVoice();
        LogInfo("TTS init: InitVoice completed");

        if (m_rustTtsUseSsml == false && m_rustTts)
        {
            // Sherpa/cloud non-Azure path synthesizes plain text directly.
            LogInfo("TTS init: skipping InitPhoneConverter for non-SSML voice");
        }
        else
        {
            LogInfo("TTS init: InitPhoneConverter starting");
            InitPhoneConverter();
            LogInfo("TTS init: InitPhoneConverter completed");
        }

        return S_OK;
    }
    catch (const std::bad_alloc&)
    {
        LogCritical("Out of memory");
        return E_OUTOFMEMORY;
    }
    catch (const std::system_error& ex)
    {
        return OnException(ex, "TTS init: voice '{}' cannot be initialized: {}", pToken);
    }
    catch (const std::invalid_argument& ex)
    {
        return OnException(ex, "TTS init: voice '{}' cannot be initialized: {}", pToken);
    }
    catch (const std::exception& ex)
    {
        return OnException(ex, "TTS init: voice '{}' cannot be initialized: {}", pToken);
    }
    catch (...) // C++ exceptions should not cross COM boundary
    {
        LogErr("TTS init: voice '{}' cannot be initialized: Unknown error", pToken);
        return E_FAIL;
    }
}


// ISpTTSEngine Implementation 

STDMETHODIMP CTTSEngine::Speak(DWORD /*dwSpeakFlags*/,
    REFGUID /*rguidFormatId*/,
    const WAVEFORMATEX* pWaveFormatEx,
    const SPVTEXTFRAG* pTextFragList,
    ISpTTSEngineSite* pOutputSite) noexcept
{
    // Only create scope tracer for trace level to avoid overhead
    if (logger.should_log(spdlog::level::trace))
    {
        static ScopeTracer tracer("Speak: begin", "Speak: end");
    }

    try
    {
        // Check args (avoid legacy SP_IS_BAD_* probes which can fault in modern processes).
        if (!pOutputSite || !pTextFragList)
        {
            if (logger.should_log(spdlog::level::warn))
                LogWarn("Speak: bad input pointers");
            return E_INVALIDARG;
        }

        if (!m_rustTts)
        {
            if (logger.should_log(spdlog::level::err))
                LogErr("Speak: no RustTts engine initialized");
            return SPERR_UNINITIALIZED;
        }

        // Clear m_pOutputSite automatically when Speak is completed
        ScopeGuard siteDeleter([this]()
            {
                std::lock_guard<std::recursive_mutex> lock(m_outputSiteMutex);
                if (m_pOutputSite)
                {
                    m_pOutputSite->Release();
                    m_pOutputSite = nullptr;
                }
            });

        // Store the output site with proper reference counting
        {
            std::lock_guard<std::recursive_mutex> lock(m_outputSiteMutex);
            if (pOutputSite)
            {
                pOutputSite->AddRef();
                m_pOutputSite = pOutputSite;
            }
        }

        m_compensatedSilenceWritten = false;
        m_compensatedSilentBytes = 0;
        m_lastSilentBytes = 0;
        m_thisSpeakStartedTicks = _GetTickCount();

        // Clear boundary queue for this utterance
        m_pendingBoundaries.clear();
        m_boundaryIndex = 0;
        m_totalAudioBytesWritten = 0;
        // Previous utterance's mark strings can go — its events were pumped
        m_markEventNames.clear();
        // Word-position recovery cursor (see the boundary callback)
        m_boundarySearchPos = 0;

        // What there is to say. Plain text is cut into pieces; markup goes to
        // the runtime whole, since a cut could fall inside a tag.
        std::wstring wideText;
        bool useSsml = m_rustTtsUseSsml;

        // Check for PUA sentinel: \uE000\uE001 + format selector
        // \uE002 = SSML, \uE003 = Speech Markdown
        bool sentinelDetected = false;
        if (pTextFragList && pTextFragList->pTextStart && pTextFragList->ulTextLen >= 3)
        {
            const wchar_t* rawText = pTextFragList->pTextStart;
            ULONG rawLen = pTextFragList->ulTextLen;

            // Log first 80 chars of raw text for debugging
            if (logger.should_log(spdlog::level::info))
            {
                std::wstring preview(rawText, rawLen > 80 ? 80 : rawLen);
                LogInfo("Speak: raw frag[0] len={} first80='{}'", rawLen, WStringToUTF8(preview));
                if (rawLen >= 1)
                    LogInfo("Speak: char[0]=U+{:04X} char[1]=U+{:04X} char[2]=U+{:04X}",
                            static_cast<unsigned>(rawText[0]),
                            rawLen >= 2 ? static_cast<unsigned>(rawText[1]) : 0,
                            rawLen >= 3 ? static_cast<unsigned>(rawText[2]) : 0);
            }

            if (rawText[0] == L'\uE000' &&
                rawLen >= 2 && rawText[1] == L'\uE001' &&
                rawLen >= 3)
            {
                wchar_t fmt = rawText[2];
                if (fmt == L'\uE002' || fmt == L'\uE003')
                {
                    std::wstring payload(rawText + 3, rawLen - 3);
                    if (payload.empty())
                    {
                        FinishSimulatingBookmarkEvents(m_compensatedSilentBytes);
                        return S_OK;
                    }

                    // Normalize SSML: ensure <speak> tag has required attributes for Azure
                    if (fmt == L'\uE002')
                    {
                        // Check if payload starts with <speak
                        std::wstring lower = payload;
                        if (lower.size() > 6) std::transform(lower.begin(), lower.begin() + 6, lower.begin(), ::towlower);
                        if (lower.starts_with(L"<speak"))
                        {
                            // Check if version= attribute is present
                            if (lower.find(L"version=") == std::wstring::npos ||
                                lower.find(L"xmlns=") == std::wstring::npos)
                            {
                                // Extract content inside existing <speak...> tag
                                auto closeTag = payload.find(L'>');
                                auto endTag = payload.rfind(L"</speak>");
                                if (closeTag != std::wstring::npos && endTag != std::wstring::npos && endTag > closeTag)
                                {
                                    std::wstring inner = payload.substr(closeTag + 1, endTag - closeTag - 1);
                                    payload = L"<speak version=\"1.0\" xmlns=\"http://www.w3.org/2001/10/synthesis\" xml:lang=\"en-US\">" + inner + L"</speak>";
                                }
                            }
                        }
                        else
                        {
                            // Not a full <speak> document — wrap it
                            payload = L"<speak version=\"1.0\" xmlns=\"http://www.w3.org/2001/10/synthesis\" xml:lang=\"en-US\">" + payload + L"</speak>";
                        }
                    }

                    wideText = std::move(payload);
                useSsml = true; // Both SSML and SpeechMarkdown go through tts_speak_ssml
                sentinelDetected = true;

                    // Offset map: payload position i → source position i + 3 (sentinel length)
                    m_plainToSapiMap.clear();
                    m_plainToSapiMap.reserve(wideText.size());
                    for (size_t i = 0; i < wideText.size(); i++)
                        m_plainToSapiMap.push_back(static_cast<ULONG>(i + 3));

                    if (logger.should_log(spdlog::level::info))
                        LogInfo("Speak: PUA sentinel detected, mode={}", fmt == L'\uE002' ? "SSML" : "SpeechMarkdown");
                }
            }
        }

        if (!sentinelDetected)
        {
            m_plainSpeakText.clear();
            if (m_rustTtsUseSsml)
            {
                if (!BuildSSML(pTextFragList))
                {
                    if (logger.should_log(spdlog::level::debug))
                        LogDebug("Speak: RustTts SSML built with no speech content");
                    FinishSimulatingBookmarkEvents(m_compensatedSilentBytes);
                    return S_OK;
                }
                wideText = m_ssml;
            }
            else
            {
                std::wstring plainTextW = ExtractSherpaPlainTextWithMap(pTextFragList);
                if (plainTextW.empty())
                {
                    FinishSimulatingBookmarkEvents(m_compensatedSilentBytes);
                    return S_OK;
                }
                m_plainSpeakText = std::move(plainTextW);
                wideText = m_plainSpeakText;
            }
        }
        else
        {
            // Sentinel payload text has no 1:1 source mapping here — leave
            // m_plainSpeakText empty; offset-less boundaries are dropped.
            m_plainSpeakText.clear();
        }

        // SAPI's volume for this utterance: 0 to 100, 100 being the voice's own
        // level. The runtime scales the samples by it. SAPI does not do that for
        // an engine, so until now the setting had no effect on any VoiceGarden
        // voice: the only place it was read was BuildSSML, which no voice uses.
        // The worker applies it: the runtime's settings belong to its thread.
        float volume = 1.0f;
        {
            USHORT sapiVolume = 100;
            if (FAILED(pOutputSite->GetVolume(&sapiVolume)))
                sapiVolume = 100;
            volume = static_cast<float>(sapiVolume) / 100.0f;
        }
        // Word events are placed in bytes of the audio SAPI asked for.
        m_bytesPerSecond = pWaveFormatEx && pWaveFormatEx->nAvgBytesPerSec
            ? static_cast<double>(pWaveFormatEx->nAvgBytesPerSec) : 24000.0 * 2;

        // Synthesis on a worker thread, a piece of text at a time; this thread
        // hands the result to SAPI in order and watches for a cancel.
        m_stopRequested = false;
        m_utteranceAudioBytes = 0;
        m_queue.Clear();
        if (logger.should_log(spdlog::level::info))
            LogInfo("Speak: RustTts generation begin ({} chars, volume {}, {} Hz)",
                    wideText.size(), static_cast<int>(volume * 100.0f),
                    pWaveFormatEx ? pWaveFormatEx->nSamplesPerSec : 0);

        bool completed = false;
        m_worker = std::thread(&CTTSEngine::SynthesizeOnWorker, this, std::move(wideText), useSsml, volume);
        // On every way out: stop the worker, wait for it, drop what is left.
        // Nothing may still be using the engine or the runtime once Speak
        // returns. A cancel calls the runtime's stop: its local engines check
        // it between chunks and between sentences.
        ScopeGuard stopWorker([this, &completed]() noexcept
            {
                m_stopRequested = true;
                if (!completed)
                    m_rustTts->Stop();
                m_queue.Wake();
                if (m_worker.joinable())
                    m_worker.join();
                m_queue.Clear();
            });

        const size_t prebufferBytes = static_cast<size_t>(SynthesisPipeline::kPrebufferSeconds * m_bytesPerSecond);
        bool startedWriting = false;
        for (;;)
        {
            SynthesisPipeline::QueueItem item;
            switch (m_queue.WaitAndPop(item, 50))
            {
            case SynthesisPipeline::Queue::Pop::Timeout:
                // A model can be a long time making its first audio.
                if (SiteAborted())
                    return S_OK;
                continue;
            case SynthesisPipeline::Queue::Pop::Closed:
                completed = true;
                break;
            case SynthesisPipeline::Queue::Pop::Item:
                break;
            }
            if (completed || item.last)
            {
                completed = true;
                break;
            }

            if (!startedWriting && !item.audio.empty())
            {
                // A cushion for the speaker before the first write. The audio
                // in hand counts towards it. An utterance shorter than the
                // cushion is all there is: the wait ends when the worker is
                // done, and never lasts more than two seconds in any case.
                startedWriting = true;
                const size_t stillWanted = item.audio.size() < prebufferBytes ? prebufferBytes - item.audio.size() : 0;
                const ULONGLONG waitBegan = GetTickCount64();
                for (;;)
                {
                    const auto waited = m_queue.WaitForAudio(stillWanted, 50);
                    if (waited != SynthesisPipeline::Queue::Wait::Timeout)
                        break;   // enough audio, or the worker is done
                    if (SiteAborted())
                        return S_OK;
                    if (GetTickCount64() - waitBegan > 2000)
                        break;
                }
            }

            if (!item.events.empty())
                m_pOutputSite->AddEvents(item.events.data(), static_cast<ULONG>(item.events.size()));
            if (!item.audio.empty())
            {
                // Returns 0 when SAPI would not take the audio.
                if (OnAudioData(item.audio.data(), static_cast<ULONG>(item.audio.size())) == 0)
                    return S_OK;
            }
            if (SiteAborted())
                return S_OK;
        }

        if (logger.should_log(spdlog::level::info))
            LogInfo("Speak: RustTts generation end");
        m_lastSpeakCompletedTicks = _GetTickCount();

        return S_OK;
    }
    catch (const std::bad_alloc&)
    {
        if (logger.should_log(spdlog::level::critical))
            LogCritical("Out of memory");
        return E_OUTOFMEMORY;
    }
    catch (const std::system_error& ex)
    {
        return OnException(ex, "Speak: {}");
    }
    catch (const std::exception& ex)
    {
        return OnException(ex, "Speak: {}");
    }
    catch (...) // C++ exceptions should not cross COM boundary
    {
        if (logger.should_log(spdlog::level::err))
            LogErr("Speak: Unknown error");
        return E_FAIL;
    }
} /* CTTSEngine::Speak */

bool CTTSEngine::SiteAborted() const noexcept
{
    // Called on SAPI's thread only, the thread Speak() was entered on.
    return m_pOutputSite != nullptr && (m_pOutputSite->GetActions() & SPVES_ABORT) != 0;
}

// The worker thread of an utterance. Synthesises the text a sentence at a
// time; the runtime's callbacks (registered in InitRustTtsVoice) add what each
// sentence produces to m_piece, which is handed to the queue here.
void CTTSEngine::SynthesizeOnWorker(std::wstring text, bool useSsml, float volume)
{
    try
    {
        SynthesizeOnWorkerImpl(text, useSsml, volume);
    }
    catch (const std::exception& ex)
    {
        // Nothing may escape a thread of its own: it would end the process.
        LogErr("Speak: synthesis failed: {}", ex.what());
    }
    catch (...)
    {
        LogErr("Speak: synthesis failed");
    }

    // However it ended, SAPI's thread is waiting to be told.
    SynthesisPipeline::QueueItem last;
    last.last = true;
    m_queue.Push(std::move(last), SIZE_MAX, m_stopRequested);
    m_queue.Close();
}

void CTTSEngine::SynthesizeOnWorkerImpl(const std::wstring& text, bool useSsml, float volume)
{
    const size_t prebufferBytes = static_cast<size_t>(SynthesisPipeline::kPrebufferSeconds * m_bytesPerSecond);
    const size_t maxLeadBytes = static_cast<size_t>(SynthesisPipeline::kMaxLeadSeconds * m_bytesPerSecond);
    bool first = true;
    unsigned failures = 0;

    for (size_t at = 0; at < text.size() && !m_stopRequested;)
    {
        // The space after a sentence belongs to no piece.
        while (at < text.size() && SynthesisPipeline::IsSpace(text[at]))
            ++at;
        if (at >= text.size())
            break;

        // Plain text is cut at sentence ends. Markup goes whole: a cut could
        // fall inside a tag, and a document is one request to a provider.
        const size_t end = useSsml ? text.size() : SynthesisPipeline::FindPieceEnd(text, at);

        m_piece = SynthesisPipeline::PieceAssembler();
        m_pieceStart = at;
        m_boundarySearchPos = at;
        // The first sentence goes as soon as there is a cushion to play, so
        // that speech starts early; a later one is kept until it is complete,
        // so that its word events can be placed in step — and so is the first
        // one, once the voice has shown that it hands its events over only
        // after a sentence is complete. A sentence is never kept past the most
        // the worker may run ahead, which would leave the speaker idle.
        m_flushAtBytes = (first && !m_holdFromStart) ? prebufferBytes : maxLeadBytes;
        if (first)
            m_rustTts->SetVolume(volume);

        const ULONGLONG began = GetTickCount64();
        bool spoken = false;
        try
        {
            const std::string piece = WStringToUTF8(text.substr(at, end - at));
            spoken = useSsml ? m_rustTts->SpeakSsml(piece) : m_rustTts->Speak(piece);
        }
        catch (const std::exception& ex)
        {
            LogErr("RustTts synthesis failed: {}", ex.what());
        }
        const double seconds = static_cast<double>(GetTickCount64() - began) / 1000.0;

        if (m_stopRequested)
            break;   // cancelled: what the piece made is not wanted

        const size_t madeBytes = m_piece.Bytes();
        const size_t events = m_piece.Events();
        EmitPiece(true);

        // Did this voice hold its word events back until the sentence was
        // complete? Most of them, and more than one: one last event after
        // the last chunk is the ordinary case for a voice in step.
        if (!m_holdFromStart && m_piece.LateEvents() >= 2 && m_piece.LateEvents() * 2 >= events)
        {
            m_holdFromStart = true;
            LogInfo("Speak: this voice hands its word events over after a sentence is complete; sentences are kept until they are");
        }

        if (!spoken)
        {
            // The piece came to nothing (a provider's refusal, a network
            // failure). The utterance goes on without it; two in a row end it.
            LogWarn("Speak: the piece at {} ({} chars) produced no speech", at, end - at);
            if (++failures >= 2)
                break;
        }
        else
        {
            failures = 0;
        }
        if (logger.should_log(spdlog::level::debug))
            LogDebug("Speak: piece {}-{} made {} bytes in {:.2f} s", at, end, madeBytes, seconds);
        first = false;
        at = end;
    }
}

// Hands what the piece in hand has produced to the queue, in order. With
// `complete` the piece is finished; otherwise what is there goes now, and the
// rest of the piece follows as it comes.
void CTTSEngine::EmitPiece(bool complete)
{
    // Worker thread only.
    auto items = m_piece.Release(m_utteranceAudioBytes, m_bytesPerSecond, complete);
    const size_t maxLeadBytes = static_cast<size_t>(SynthesisPipeline::kMaxLeadSeconds * m_bytesPerSecond);
    for (auto& item : items)
    {
        m_utteranceAudioBytes += item.audio.size();
        if (!m_queue.Push(std::move(item), maxLeadBytes, m_stopRequested))
            return;   // cancelled: the rest is not wanted
    }
    if (!complete)
        m_flushAtBytes = 0;
}

STDMETHODIMP CTTSEngine::GetOutputFormat(const GUID* /*pTargetFormatId*/, const WAVEFORMATEX* /*pTargetWaveFormatEx*/,
    GUID* pDesiredFormatId, WAVEFORMATEX** ppCoMemDesiredWaveFormatEx) noexcept
{
    // For offline voices, prefer model sample rate from registry metadata.
    {
        DWORD sampleRate = 0;

        // Token metadata from model catalog.
        if (m_cpToken)
        {
            CComPtr<ISpDataKey> pConfigKey;
            if (SUCCEEDED(m_cpToken->OpenKey(L"VoiceGardenConfig", &pConfigKey)) && pConfigKey)
                (void)pConfigKey->GetDWORD(L"SampleRate", &sampleRate);
        }

        if (sampleRate > 0)
        {
            auto pickFormat = [](DWORD sr) -> SPSTREAMFORMAT {
                switch (sr)
                {
                case 8000: return SPSF_8kHz16BitMono;
                case 11025: return SPSF_11kHz16BitMono;
                case 12000: return SPSF_12kHz16BitMono;
                case 16000: return SPSF_16kHz16BitMono;
                case 22050: return SPSF_22kHz16BitMono;
                case 24000: return SPSF_24kHz16BitMono;
                case 32000: return SPSF_32kHz16BitMono;
                case 44100: return SPSF_44kHz16BitMono;
                case 48000: return SPSF_48kHz16BitMono;
                default:
                    if (sr <= 9512) return SPSF_8kHz16BitMono;
                    if (sr <= 11512) return SPSF_11kHz16BitMono;
                    if (sr <= 14000) return SPSF_12kHz16BitMono;
                    if (sr <= 19025) return SPSF_16kHz16BitMono;
                    if (sr <= 23025) return SPSF_22kHz16BitMono;
                    if (sr <= 28000) return SPSF_24kHz16BitMono;
                    if (sr <= 38050) return SPSF_32kHz16BitMono;
                    if (sr <= 46050) return SPSF_44kHz16BitMono;
                    return SPSF_48kHz16BitMono;
                }
            };

            const SPSTREAMFORMAT fmt = pickFormat(sampleRate);
            return SpConvertStreamFormatEnum(fmt, pDesiredFormatId, ppCoMemDesiredWaveFormatEx);
        }
    }

    // Default
    return SpConvertStreamFormatEnum(SPSF_24kHz16BitMono, pDesiredFormatId, ppCoMemDesiredWaveFormatEx);
}


// Other Member Functions

void CTTSEngine::InitPhoneConverter()
{
    LANGID lang = 0;
    HRESULT hr = SpGetLanguageFromToken(m_cpToken, &lang);
    if (FAILED(hr))
        throw std::system_error(hr, sapi_category(), "Attribute 'Language' is missing");

    CComPtr<ISpDataKey> pAttrKey;
    CSpDynamicString locale;
    if (SUCCEEDED(m_cpToken->OpenKey(SPTOKENKEY_ATTRIBUTES, &pAttrKey))
        && SUCCEEDED(pAttrKey->GetStringValue(L"Locale", &locale)))
    {
        m_localeName = locale;
    }
    else
    {
        m_localeName = L"en-US";
    }

    CheckSapiHr(SpCreatePhoneConverter(lang, nullptr, nullptr, &m_phoneConverter));
}

void CTTSEngine::InitVoice()
{
    CComPtr<ISpDataKey> pConfigKey;

    LogInfo("TTS init: opening VoiceGardenConfig key");
    HRESULT hr = m_cpToken->OpenKey(L"VoiceGardenConfig", &pConfigKey); // this key must exist
    LogInfo("TTS init: OpenKey VoiceGardenConfig returned hr={:#x}", static_cast<unsigned int>(hr));
    if (FAILED(hr))
        throw std::system_error(hr, sapi_category(), "Subkey 'VoiceGardenConfig' is missing");

    DWORD dwErrorMode;
    hr = pConfigKey->GetDWORD(L"ErrorMode", &dwErrorMode);
    if (FAILED(hr)) dwErrorMode = 0;
    m_errorMode = (ErrorMode)std::clamp(dwErrorMode, 0UL, 2UL);

    // All voices route through rust-tts-wrapper (tts_wrapper.dll).
    if (InitRustTtsVoice(pConfigKey))
        return;

    throw std::invalid_argument("Invalid VoiceGardenConfig configuration.");
}

// Returns true if hr indicates that the value is not found. Throws on other error.
inline static bool CheckHrNotFound(HRESULT hr)
{
    if (hr == SPERR_NOT_FOUND)
        return true;
    CheckSapiHr(hr);
    return false;
}


// Legacy -> canonical model IDs from the sherpa-onnx registry
// canonicalisations (2026-08-10 and 2026-08-18 syncs; rust-tts-wrapper
// 0.3.17+ resolves model files at <modelPath>/<modelId> and hard-fails when
// the ID is missing from its embedded registry, so installed directories
// still using a legacy name are renamed in place to keep existing voices
// working. Entries chain across syncs: pre-2026-08-10 names map straight to
// their 2026-08-18 canonical ID.)
static const struct { const wchar_t* legacy; const wchar_t* canonical; }
kLegacySherpaModelIds[] = {
    { L"cantonese-fs-xiaomaiiwn", L"cantonese-yue-xiaomaiiwn" },
    { L"icefall-fs-aishell3", L"icefall-zh-aishell3" },
    { L"icefall-fs-baker", L"icefall-zh-baker" },
    { L"icefall-fs-en", L"icefall-zh_en-zh-en" },
    { L"icefall-fs-ljspeech", L"icefall-en-ljspeech" },
    { L"icefall-fs-ljspeech-low", L"icefall-en-ljspeech-low" },
    { L"icefall-fs-ljspeech-medium", L"icefall-en-ljspeech-medium" },
    { L"inflect-fs-micro-v2", L"inflect-en-micro-v2" },
    { L"inflect-fs-nano-v2", L"inflect-en-nano-v2" },
    { L"kokoro-en-en-19", L"kokoro-en-v0_19" },
    { L"kokoro-zh_en-int8-multi", L"kokoro-zh_en-int8" },
    { L"ljs-fs-unknown", L"ljs-en-ljspeech" },
    { L"matcha-fs-khadijah", L"matcha-fa_en-khadijah" },
    { L"matcha-fs-musa", L"matcha-fa_en-musa" },
    { L"melo-fs-en", L"melo-en-melo-tts" },
    { L"melo-fs-zh_en", L"melo-zh_en-melo-tts" },
    { L"micro-fs-v0_8", L"micro-en-v0_8" },
    { L"mimic3-af-google-low", L"mimic3-af_ZA-google-low" },
    { L"mimic3-af-google-nwu_low", L"mimic3-af_ZA-google-low" },
    { L"mimic3-bn-multi", L"mimic3-bn-multi_low" },
    { L"mimic3-el-rapunzelina", L"mimic3-el_GR-rapunzelina_low" },
    { L"mimic3-el-rapunzelina_low", L"mimic3-el_GR-rapunzelina_low" },
    { L"mimic3-es-m-ailabs_low", L"mimic3-es_ES-m-low" },
    { L"mimic3-es-m-low", L"mimic3-es_ES-m-low" },
    { L"mimic3-fa-haaniye", L"mimic3-fa-haaniye_low" },
    { L"mimic3-fi-harri-tapani", L"mimic3-fi_FI-harri-tapani" },
    { L"mimic3-gu-cmu-low", L"mimic3-gu_IN-cmu-low" },
    { L"mimic3-hu-diana-low", L"mimic3-hu_HU-diana-low" },
    { L"mimic3-ko-kss", L"mimic3-ko_KO-kss_low" },
    { L"mimic3-ko-kss_low", L"mimic3-ko_KO-kss_low" },
    { L"mimic3-ne-ne-low", L"mimic3-ne_NP-ne-low" },
    { L"mimic3-pl-m-ailabs_low", L"mimic3-pl_PL-m-low" },
    { L"mimic3-pl-m-low", L"mimic3-pl_PL-m-low" },
    { L"mimic3-tn-google-low", L"mimic3-tn_ZA-google-low" },
    { L"mimic3-tn-google-nwu_low", L"mimic3-tn_ZA-google-low" },
    { L"mimic3-vi-vais1000", L"mimic3-vi_VN-vais1000_low" },
    { L"mimic3-vi-vais1000_low", L"mimic3-vi_VN-vais1000_low" },
    { L"mini-fs-v0_1-fp16", L"mini-en-v0_1-fp16" },
    { L"mini-fs-v0_8", L"mini-en-v0_8" },
    { L"nano-fs-v0_1-fp16", L"nano-en-v0_1-fp16" },
    { L"nano-fs-v0_2-fp16", L"nano-en-v0_2-fp16" },
    { L"nano-fs-v0_8-fp32", L"nano-en-v0_8" },
    { L"nano-fs-v0_8-int8", L"nano-en-v0_8-int8" },
    { L"piper-ar-SA_dii-high", L"piper-ar_JO-SA_dii-high" },
    { L"piper-ar-SA_miro-high", L"piper-ar_JO-SA_miro-high" },
    { L"piper-ar-SA_miro_V2-high", L"piper-ar_JO-SA_miro_V2-high" },
    { L"piper-ar-kareem-low", L"piper-ar_JO-kareem-low" },
    { L"piper-ar-kareem-medium", L"piper-ar_JO-kareem-medium" },
    { L"piper-ca-upc_ona-low", L"piper-ca_ES-upc_ona-low" },
    { L"piper-ca-upc_ona-medium", L"piper-ca_ES-upc_ona-medium" },
    { L"piper-ca-upc_pau-low", L"piper-ca_ES-upc_pau-low" },
    { L"piper-cs-jirka-low", L"piper-cs_CZ-jirka-low" },
    { L"piper-cs-jirka-medium", L"piper-cs_CZ-jirka-medium" },
    { L"piper-cy-bu_tts-medium", L"piper-cy_GB-bu_tts-medium" },
    { L"piper-cy-gwryw_gogleddol-medium", L"piper-cy_GB-gwryw_gogleddol-medium" },
    { L"piper-da-talesyntese-medium", L"piper-da_DK-talesyntese-medium" },
    { L"piper-de-dii-high", L"piper-de_DE-dii-high" },
    { L"piper-de-eva_k-low", L"piper-de_DE-eva_k-low" },
    { L"piper-de-glados-high", L"piper-de_DE-glados-high" },
    { L"piper-de-glados-low", L"piper-de_DE-glados-low" },
    { L"piper-de-glados-medium", L"piper-de_DE-glados-medium" },
    { L"piper-de-glados_turret-high", L"piper-de_DE-glados_turret-high" },
    { L"piper-de-glados_turret-low", L"piper-de_DE-glados_turret-low" },
    { L"piper-de-glados_turret-medium", L"piper-de_DE-glados_turret-medium" },
    { L"piper-de-karlsson-low", L"piper-de_DE-karlsson-low" },
    { L"piper-de-kerstin-low", L"piper-de_DE-kerstin-low" },
    { L"piper-de-miro-high", L"piper-de_DE-miro-high" },
    { L"piper-de-pavoque-low", L"piper-de_DE-pavoque-low" },
    { L"piper-de-ramona-low", L"piper-de_DE-ramona-low" },
    { L"piper-de-thorsten-high", L"piper-de_DE-thorsten-high" },
    { L"piper-de-thorsten-low", L"piper-de_DE-thorsten-low" },
    { L"piper-de-thorsten-medium", L"piper-de_DE-thorsten-medium" },
    { L"piper-de-thorsten_emotional-medium", L"piper-de_DE-thorsten_emotional-medium" },
    { L"piper-el-rapunzelina-low", L"piper-el_GR-rapunzelina-low" },
    { L"piper-en-alan-low", L"piper-en_GB-alan-low" },
    { L"piper-en-alan-medium", L"piper-en_GB-alan-medium" },
    { L"piper-en-alba-medium", L"piper-en_GB-alba-medium" },
    { L"piper-en-amy-low", L"piper-en_US-amy-low" },
    { L"piper-en-amy-medium", L"piper-en_US-amy-medium" },
    { L"piper-en-arctic-medium", L"piper-en_US-arctic-medium" },
    { L"piper-en-aru-medium", L"piper-en_GB-aru-medium" },
    { L"piper-en-bryce-medium", L"piper-en_US-bryce-medium" },
    { L"piper-en-cori-high", L"piper-en_GB-cori-high" },
    { L"piper-en-cori-medium", L"piper-en_GB-cori-medium" },
    { L"piper-en-danny-low", L"piper-en_US-danny-low" },
    { L"piper-en-dii-high", L"piper-en_GB-dii-high" },
    { L"piper-en-glados", L"piper-en_US-glados" },
    { L"piper-en-glados-high", L"piper-en_US-glados-high" },
    { L"piper-en-hfc_female-medium", L"piper-en_US-hfc_female-medium" },
    { L"piper-en-hfc_male-medium", L"piper-en_US-hfc_male-medium" },
    { L"piper-en-jenny_dioco-medium", L"piper-en_GB-jenny_dioco-medium" },
    { L"piper-en-joe-medium", L"piper-en_US-joe-medium" },
    { L"piper-en-john-medium", L"piper-en_US-john-medium" },
    { L"piper-en-kathleen-low", L"piper-en_US-kathleen-low" },
    { L"piper-en-kristin-medium", L"piper-en_US-kristin-medium" },
    { L"piper-en-kusal-medium", L"piper-en_US-kusal-medium" },
    { L"piper-en-l2arctic-medium", L"piper-en_US-l2arctic-medium" },
    { L"piper-en-lessac-high", L"piper-en_US-lessac-high" },
    { L"piper-en-lessac-low", L"piper-en_US-lessac-low" },
    { L"piper-en-lessac-medium", L"piper-en_US-lessac-medium" },
    { L"piper-en-libritts-high", L"piper-en_US-libritts-high" },
    { L"piper-en-libritts_r-medium", L"piper-en_US-libritts_r-medium" },
    { L"piper-en-ljspeech-high", L"piper-en_US-ljspeech-high" },
    { L"piper-en-ljspeech-medium", L"piper-en_US-ljspeech-medium" },
    { L"piper-en-miro-high", L"piper-en_GB-miro-high" },
    { L"piper-en-norman-medium", L"piper-en_US-norman-medium" },
    { L"piper-en-northern_english_male-medium", L"piper-en_GB-northern_english_male-medium" },
    { L"piper-en-reza_ibrahim-medium", L"piper-en_US-reza_ibrahim-medium" },
    { L"piper-en-ryan-high", L"piper-en_US-ryan-high" },
    { L"piper-en-ryan-low", L"piper-en_US-ryan-low" },
    { L"piper-en-ryan-medium", L"piper-en_US-ryan-medium" },
    { L"piper-en-sam-medium", L"piper-en_US-sam-medium" },
    { L"piper-en-semaine-medium", L"piper-en_GB-semaine-medium" },
    { L"piper-en-southern_english_female-low", L"piper-en_GB-southern_english_female-low" },
    { L"piper-en-southern_english_female-medium", L"piper-en_GB-southern_english_female-medium" },
    { L"piper-en-southern_english_female_medium", L"piper-en_GB-southern_english_female_medium" },
    { L"piper-en-southern_english_male-medium", L"piper-en_GB-southern_english_male-medium" },
    { L"piper-en-sweetbbak-amy", L"piper-en_GB-sweetbbak-amy" },
    { L"piper-en-vctk-medium", L"piper-en_GB-vctk-medium" },
    { L"piper-es-ald-medium", L"piper-es_MX-ald-medium" },
    { L"piper-es-carlfm-low", L"piper-es_ES-carlfm-low" },
    { L"piper-es-claude-high", L"piper-es_MX-claude-high" },
    { L"piper-es-daniela-high", L"piper-es_AR-daniela-high" },
    { L"piper-es-davefx-medium", L"piper-es_ES-davefx-medium" },
    { L"piper-es-miro-high", L"piper-es_ES-miro-high" },
    { L"piper-es-sharvard-medium", L"piper-es_ES-sharvard-medium" },
    { L"piper-eu-antton-medium", L"piper-eu_ES-antton-medium" },
    { L"piper-eu-maider-medium", L"piper-eu_ES-maider-medium" },
    { L"piper-fa-amir-medium", L"piper-fa_IR-amir-medium" },
    { L"piper-fa-ganji-medium", L"piper-fa_IR-ganji-medium" },
    { L"piper-fa-ganji_adabi-medium", L"piper-fa_IR-ganji_adabi-medium" },
    { L"piper-fa-gyro-medium", L"piper-fa_IR-gyro-medium" },
    { L"piper-fa-reza_ibrahim-medium", L"piper-fa_IR-reza_ibrahim-medium" },
    { L"piper-fa-rezahedayatfar-ibrahimwalk", L"piper-fa_en-rezahedayatfar-ibrahimwalk" },
    { L"piper-fi-harri-low", L"piper-fi_FI-harri-low" },
    { L"piper-fi-harri-medium", L"piper-fi_FI-harri-medium" },
    { L"piper-fr-gilles-low", L"piper-fr_FR-gilles-low" },
    { L"piper-fr-miro-high", L"piper-fr_FR-miro-high" },
    { L"piper-fr-siwis-low", L"piper-fr_FR-siwis-low" },
    { L"piper-fr-siwis-medium", L"piper-fr_FR-siwis-medium" },
    { L"piper-fr-tjiho-model1", L"piper-fr_FR-tjiho-model1" },
    { L"piper-fr-tjiho-model2", L"piper-fr_FR-tjiho-model2" },
    { L"piper-fr-tjiho-model3", L"piper-fr_FR-tjiho-model3" },
    { L"piper-fr-tom-medium", L"piper-fr_FR-tom-medium" },
    { L"piper-fr-upmc-medium", L"piper-fr_FR-upmc-medium" },
    { L"piper-fs-glados-medium", L"piper-es-glados-medium" },
    { L"piper-fs-haaniye_low", L"piper-fa-haaniye_low" },
    { L"piper-hi-pratham-medium", L"piper-hi_IN-pratham-medium" },
    { L"piper-hi-priyamvada-medium", L"piper-hi_IN-priyamvada-medium" },
    { L"piper-hi-rohan-medium", L"piper-hi_IN-rohan-medium" },
    { L"piper-hu-anna-medium", L"piper-hu_HU-anna-medium" },
    { L"piper-hu-berta-medium", L"piper-hu_HU-berta-medium" },
    { L"piper-hu-imre-medium", L"piper-hu_HU-imre-medium" },
    { L"piper-id-news_tts-medium", L"piper-id_ID-news_tts-medium" },
    { L"piper-is-bui-medium", L"piper-is_IS-bui-medium" },
    { L"piper-is-salka-medium", L"piper-is_IS-salka-medium" },
    { L"piper-is-steinn-medium", L"piper-is_IS-steinn-medium" },
    { L"piper-is-ugla-medium", L"piper-is_IS-ugla-medium" },
    { L"piper-it-dii-high", L"piper-it_IT-dii-high" },
    { L"piper-it-miro-high", L"piper-it_IT-miro-high" },
    { L"piper-it-paola-medium", L"piper-it_IT-paola-medium" },
    { L"piper-it-riccardo-low", L"piper-it_IT-riccardo-low" },
    { L"piper-ka-natia-medium", L"piper-ka_GE-natia-medium" },
    { L"piper-kk-iseke-low", L"piper-kk_KZ-iseke-low" },
    { L"piper-kk-issai-high", L"piper-kk_KZ-issai-high" },
    { L"piper-kk-raya-low", L"piper-kk_KZ-raya-low-int8" },
    { L"piper-ku-berfin_renas-medium", L"piper-ku_TR-berfin_renas-medium" },
    { L"piper-lb-marylux-medium", L"piper-lb_LU-marylux-medium" },
    { L"piper-lv-aivars-medium", L"piper-lv_LV-aivars-medium" },
    { L"piper-ml-arjun-medium", L"piper-ml_IN-arjun-medium" },
    { L"piper-ml-meera-medium", L"piper-ml_IN-meera-medium" },
    { L"piper-ne-chitwan-medium", L"piper-ne_NP-chitwan-medium" },
    { L"piper-ne-google-low", L"piper-ne_NP-google-low" },
    { L"piper-ne-google-medium", L"piper-ne_NP-google-medium" },
    { L"piper-nl-alex-medium", L"piper-nl_NL-alex-medium" },
    { L"piper-nl-dii-high", L"piper-nl_NL-dii-high" },
    { L"piper-nl-miro-high", L"piper-nl_NL-miro-high" },
    { L"piper-nl-nathalie-low", L"piper-nl_BE-nathalie-low" },
    { L"piper-nl-nathalie-medium", L"piper-nl_BE-nathalie-medium" },
    { L"piper-nl-pim-medium", L"piper-nl_NL-pim-medium" },
    { L"piper-nl-rdh-low", L"piper-nl_BE-rdh-low" },
    { L"piper-nl-rdh-medium", L"piper-nl_BE-rdh-medium" },
    { L"piper-nl-ronnie-medium", L"piper-nl_NL-ronnie-medium" },
    { L"piper-no-talesyntese-medium", L"piper-no_NO-talesyntese-medium" },
    { L"piper-pl-bass-high", L"piper-pl_PL-bass-high" },
    { L"piper-pl-darkman-medium", L"piper-pl_PL-darkman-medium" },
    { L"piper-pl-gosia-medium", L"piper-pl_PL-gosia-medium" },
    { L"piper-pl-jarvis_wg_glos-medium", L"piper-pl_PL-jarvis_wg_glos-medium" },
    { L"piper-pl-justyna_wg_glos-medium", L"piper-pl_PL-justyna_wg_glos-medium" },
    { L"piper-pl-mc_speech-medium", L"piper-pl_PL-mc_speech-medium" },
    { L"piper-pl-meski_wg_glos-medium", L"piper-pl_PL-meski_wg_glos-medium" },
    { L"piper-pl-zenski_wg_glos-medium", L"piper-pl_PL-zenski_wg_glos-medium" },
    { L"piper-pt-cadu-medium", L"piper-pt_BR-cadu-medium" },
    { L"piper-pt-dii-high", L"piper-pt_PT-dii-high" },
    { L"piper-pt-edresson-low", L"piper-pt_BR-edresson-low" },
    { L"piper-pt-faber-medium", L"piper-pt_BR-faber-medium" },
    { L"piper-pt-jeff-medium", L"piper-pt_BR-jeff-medium" },
    { L"piper-pt-miro-high", L"piper-pt_PT-miro-high" },
    { L"piper-pt-tugao-medium", L"piper-pt_PT-tugao-medium" },
    { L"piper-ro-mihai-medium", L"piper-ro_RO-mihai-medium-int8" },
    { L"piper-ru-denis-medium", L"piper-ru_RU-denis-medium" },
    { L"piper-ru-dmitri-medium", L"piper-ru_RU-dmitri-medium" },
    { L"piper-ru-irina-medium", L"piper-ru_RU-irina-medium" },
    { L"piper-ru-ruslan-medium", L"piper-ru_RU-ruslan-medium" },
    { L"piper-sk-lili-medium", L"piper-sk_SK-lili-medium" },
    { L"piper-sl-artur-medium", L"piper-sl_SI-artur-medium" },
    { L"piper-sq-edon-medium", L"piper-sq_AL-edon-medium" },
    { L"piper-sr-serbski_institut-medium", L"piper-sr_RS-serbski_institut-medium-int8" },
    { L"piper-sv-alma-medium", L"piper-sv_SE-alma-medium" },
    { L"piper-sv-lisa-medium", L"piper-sv_SE-lisa-medium" },
    { L"piper-sv-nst-medium", L"piper-sv_SE-nst-medium" },
    { L"piper-sw-lanfrica-medium", L"piper-sw_CD-lanfrica-medium" },
    { L"piper-tr-dfki-medium", L"piper-tr_TR-dfki-medium" },
    { L"piper-tr-fahrettin-medium", L"piper-tr_TR-fahrettin-medium" },
    { L"piper-tr-fettah-medium", L"piper-tr_TR-fettah-medium" },
    { L"piper-uk-lada-low", L"piper-uk_UA-lada-low" },
    { L"piper-uk-ukrainian_tts-medium", L"piper-uk_UA-ukrainian_tts-medium" },
    { L"piper-ur-fasih-medium", L"piper-ur_PK-fasih-medium" },
    { L"piper-vi-25hours_single-low", L"piper-vi_VN-25hours_single-low" },
    { L"piper-vi-vais1000-medium", L"piper-vi_VN-vais1000-medium" },
    { L"piper-vi-vivos-low", L"piper-vi_VN-vivos-low" },
    { L"piper-zh-chaowen-medium", L"piper-zh_CN-chaowen-medium" },
    { L"piper-zh-huayan-medium", L"piper-zh_CN-huayan-medium" },
    { L"piper-zh-xiao_ya-medium", L"piper-zh_CN-xiao_ya-medium" },
    { L"tts-fs-khadijah", L"matcha-fa_en-khadijah" },
    { L"tts-fs-musa", L"matcha-fa_en-musa" },
    { L"vctk-fs-unknown", L"vctk-en-vctk" },
    { L"vits-coqui-en-vctk", L"coqui-en-vctk" },
    { L"zh-fs-abyssinvoker", L"zh-zh-abyssinvoker" },
    { L"zh-fs-bronya", L"zh-zh-bronya" },
    { L"zh-fs-doom", L"zh-zh-doom" },
    { L"zh-fs-echo", L"zh-zh-echo" },
    { L"zh-fs-eula", L"zh-zh-eula" },
    { L"zh-fs-fanchen-C", L"zh-zh-fanchen-C" },
    { L"zh-fs-fanchen-ZhiHuiLaoZhe", L"zh-zh-fanchen-ZhiHuiLaoZhe" },
    { L"zh-fs-fanchen-new", L"zh-zh-fanchen-new" },
    { L"zh-fs-fanchen-unity", L"zh-zh-fanchen-unity" },
    { L"zh-fs-fanchen-wnj", L"zh-zh-fanchen-wnj" },
    { L"zh-fs-keqing", L"zh-zh-keqing" },
    { L"zh-fs-theresa", L"zh-zh-theresa" },
    { L"zh-fs-unknown", L"zh-zh-aishell3" },
    { L"zh-fs-zenyatta", L"zh-zh-zenyatta" },
};

// If modelId names a legacy registry ID, rename the installed directory
// <modelsDir>\<legacy> to <modelsDir>\<canonical> (unless the canonical
// directory already exists) and update modelId. Paths stored in the voice
// token are rewritten best-effort — HKLM writes need elevation, and on
// failure the stale path still resolves next time because this migration
// runs on every voice initialisation.
static void MigrateLegacySherpaModelDir(const std::filesystem::path& modelsDir,
                                        std::string& modelId, ISpObjectToken* pToken)
{
    const std::wstring legacyId = StringToWString(modelId);
    for (const auto& mapping : kLegacySherpaModelIds)
    {
        if (legacyId != mapping.legacy)
            continue;

        const auto legacyDir = modelsDir / mapping.legacy;
        const auto canonicalDir = modelsDir / mapping.canonical;

        if (!std::filesystem::exists(canonicalDir))
        {
            if (!std::filesystem::exists(legacyDir))
                return; // nothing installed under either name — let the wrapper report it

            std::error_code ec;
            std::filesystem::rename(legacyDir, canonicalDir, ec);
            if (ec)
            {
                LogWarn("RustTts: failed to migrate model directory '{}' -> '{}': {}; "
                        "the voice may fail to load until it is renamed manually",
                        legacyDir.string(), canonicalDir.string(), ec.message());
                return;
            }
        }

        LogInfo("RustTts: migrated SherpaOnnx model ID '{}' -> '{}'",
                WStringToUTF8(legacyId), WStringToUTF8(mapping.canonical));
        modelId = WStringToUTF8(mapping.canonical);

        // Best-effort rewrite of the token's stored paths onto the renamed
        // directory so later loads start from the canonical name.
        if (pToken)
        {
            CComPtr<ISpDataKey> pConfigKey;
            if (SUCCEEDED(pToken->OpenKey(L"VoiceGardenConfig", &pConfigKey)) && pConfigKey)
            {
                const wchar_t* pathValues[] = {
                    L"SherpaOnnxModelPath", L"SherpaOnnxTokens", L"SherpaOnnxDataDir",
                    L"SherpaOnnxVoices", L"SherpaOnnxLexicon",
                };
                for (const wchar_t* valueName : pathValues)
                {
                    CSpDynamicString pszValue;
                    if (FAILED(pConfigKey->GetStringValue(valueName, &pszValue)) || !pszValue.m_psz)
                        continue;
                    std::wstring value(pszValue.m_psz);
                    const std::wstring legacyPrefix = legacyDir.wstring() + L"\\";
                    if (value.starts_with(legacyPrefix))
                    {
                        std::wstring fixed = canonicalDir.wstring() + L"\\" + value.substr(legacyPrefix.size());
                        pConfigKey->SetStringValue(valueName, fixed.c_str());
                    }
                }
            }
        }
        return;
    }
}

bool CTTSEngine::InitRustTtsVoice(ISpDataKey* pConfigKey)
{
    // Try to use rust-tts-wrapper for cloud engines.
    // Falls through (returns false) if tts_wrapper.dll isn't loaded,
    // so the existing GenericHttpTts / SpeechRestAPI paths are used instead.

    auto& loader = RustTts::Loader::Instance();
    if (!loader.Initialize() || !loader.IsLoaded())
    {
        LogErr("TTS init: tts_wrapper.dll not loaded — cannot initialize voice");
        return false;
    }

    // Determine engine type from registry config.
    // Cloud voices have EngineType (Azure, Edge, OpenAI, Google, etc.)
    // SherpaOnnx voices have SherpaOnnxModelPath (no EngineType).
    CSpDynamicString pszEngineType;
    CSpDynamicString pszSherpaModelPath;
    bool hasEngineType = !CheckHrNotFound(pConfigKey->GetStringValue(L"EngineType", &pszEngineType));
    bool hasSherpaPath = !CheckHrNotFound(pConfigKey->GetStringValue(L"SherpaOnnxModelPath", &pszSherpaModelPath));

    std::string engineType;
    std::string lowerType;

    if (hasEngineType)
    {
        engineType = pszEngineType.m_psz ? WStringToUTF8(std::wstring(pszEngineType.m_psz)) : "";
        lowerType = engineType;
        std::transform(lowerType.begin(), lowerType.end(), lowerType.begin(), ::tolower);
        // Sherpa EngineType maps to "sherpaonnx" in rust-tts-wrapper
        if (lowerType == "sherpa")
            lowerType = "sherpaonnx";
        // Friendly spellings for the offline engine ids that contain a dash
        if (lowerType == "qwen3local")
            lowerType = "qwen3-local";
        if (lowerType == "omnivoicelocal")
            lowerType = "omnivoice-local";
    }
    else if (hasSherpaPath)
    {
        // SherpaOnnx voice detected by SherpaOnnxModelPath (no EngineType field)
        engineType = "Sherpa";
        lowerType = "sherpaonnx"; // Rust engine ID is "sherpaonnx"
    }
    else
    {
        return false;
    }

#if !defined(VOICEGARDEN_EXPERIMENTAL_LOCAL_ENGINES)
    // The Windows GGUF runtimes can raise an illegal-instruction exception
    // during initialization. Reject existing experimental tokens before FFI.
    if (lowerType == "qwen3-local" || lowerType == "omnivoice-local")
    {
        LogWarn("RustTts: '{}' is disabled in this build", lowerType);
        return false;
    }
#endif

    // floravox is not supported by VoiceGarden (product decision, 2026-10).
    // Refuse a hand-written token here rather than hand it to the wrapper.
    if (lowerType == "floravox")
    {
        LogWarn("RustTts: floravox voices are not supported in this release");
        return false;
    }

    // All engine types are handled by rust-tts-wrapper.
    // Read credentials for the engine.

    // Read credentials from the token config
    CSpDynamicString pszVoice, pszKey, pszRegion;
    CheckHrNotFound(pConfigKey->GetStringValue(L"Voice", &pszVoice));
    CheckHrNotFound(pConfigKey->GetStringValue(L"Key", &pszKey));
    CheckHrNotFound(pConfigKey->GetStringValue(L"Region", &pszRegion));

    // A model of the wrapper's own catalogue (a Phonon voice): the wrapper
    // resolves the model's files from its id. Only a token that carries
    // nothing else is opened this way (see the engine creation below) —
    // explicit credentials always win, as they do in the wrapper itself.
    CSpDynamicString pszModelId;
    CheckHrNotFound(pConfigKey->GetStringValue(L"ModelId", &pszModelId));
    const std::string catalogueModelId = pszModelId.m_psz ? WStringToUTF8(std::wstring(pszModelId.m_psz)) : "";

    // Build credentials JSON for rust-tts-wrapper
    std::string credsJson;
    if (lowerType == "google" || lowerType == "openai" || lowerType == "elevenlabs" ||
        lowerType == "cartesia" || lowerType == "deepgram" || lowerType == "fishaudio" ||
        lowerType == "hume" || lowerType == "mistral" || lowerType == "murf" ||
        lowerType == "resemble" || lowerType == "unrealspeech" || lowerType == "upliftai" ||
        lowerType == "xai" || lowerType == "modelslab")
    {
        std::string key = pszKey.m_psz ? WStringToUTF8(std::wstring(pszKey.m_psz)) : "";
        credsJson = "{\"apiKey\":\"" + key + "\"}";
    }
    else if (lowerType == "azure")
    {
        std::string key = pszKey.m_psz ? WStringToUTF8(std::wstring(pszKey.m_psz)) : "";
        std::string region = pszRegion.m_psz ? WStringToUTF8(std::wstring(pszRegion.m_psz)) : "";
        credsJson = "{\"subscriptionKey\":\"" + key + "\",\"region\":\"" + region + "\"}";
    }
    else if (lowerType == "watson")
    {
        std::string key = pszKey.m_psz ? WStringToUTF8(std::wstring(pszKey.m_psz)) : "";
        std::string region = pszRegion.m_psz ? WStringToUTF8(std::wstring(pszRegion.m_psz)) : "";
        credsJson = "{\"apiKey\":\"" + key + "\",\"region\":\"" + region + "\"}";
    }
    else if (lowerType == "playht")
    {
        std::string key = pszKey.m_psz ? WStringToUTF8(std::wstring(pszKey.m_psz)) : "";
        std::string userId = pszRegion.m_psz ? WStringToUTF8(std::wstring(pszRegion.m_psz)) : "";
        credsJson = "{\"apiKey\":\"" + key + "\",\"userId\":\"" + userId + "\"}";
    }
    else if (lowerType == "witai")
    {
        std::string key = pszKey.m_psz ? WStringToUTF8(std::wstring(pszKey.m_psz)) : "";
        credsJson = "{\"token\":\"" + key + "\"}";
    }
    else if (lowerType == "edge")
    {
        // Edge is credential-free
        credsJson = "{}";
    }
    else if (lowerType == "qwen3-local")
    {
        // Qwen3-TTS offline (qwen3-tts.cpp / GGML): the model dir holds
        // qwen3-tts-0.6b-f16.gguf etc. The engine runtime DLL ships beside
        // rust_tts_wrapper.dll in the installer payload.
        CSpDynamicString pszQwen3Dir;
        if (!CheckHrNotFound(pConfigKey->GetStringValue(L"Qwen3ModelsDir", &pszQwen3Dir)) && pszQwen3Dir.m_psz)
        {
            std::string dir = WStringToUTF8(std::wstring(pszQwen3Dir.m_psz));
            std::replace(dir.begin(), dir.end(), '\\', '/');
            // The wrapper defaults to 4 threads — on multi-core machines that
            // wastes most of the CPU (f16 measured RTF ~4.8 at 4 threads).
            // Use all hardware threads (capped) unless the token overrides.
            CSpDynamicString pszQwen3Threads;
            DWORD hwThreads = std::thread::hardware_concurrency();
            std::string threads = std::to_string(hwThreads > 0 ? std::min<DWORD>(hwThreads, 32u) : 4u);
            if (!CheckHrNotFound(pConfigKey->GetStringValue(L"Qwen3Threads", &pszQwen3Threads)) && pszQwen3Threads.m_psz)
                threads = WStringToUTF8(std::wstring(pszQwen3Threads.m_psz));
            credsJson = "{\"modelsDir\":\"" + dir + "\",\"threads\":" + threads + "}";
            LogInfo("RustTts: qwen3-local credentials: {}", credsJson);
        }
        else
        {
            LogWarn("RustTts: qwen3-local voice has no Qwen3ModelsDir");
            return false;
        }
    }
    else if (lowerType == "omnivoice-local")
    {
        // OmniVoice offline (omnivoice.cpp / GGUF): model + codec GGUFs are
        // required; language / numSteps / seed / instruct optional.
        CSpDynamicString pszOvModel, pszOvCodec, pszOvLang, pszOvInstruct;
        bool hasModel = !CheckHrNotFound(pConfigKey->GetStringValue(L"OmniVoiceModelPath", &pszOvModel)) && pszOvModel.m_psz;
        bool hasCodec = !CheckHrNotFound(pConfigKey->GetStringValue(L"OmniVoiceCodecPath", &pszOvCodec)) && pszOvCodec.m_psz;
        if (hasModel && hasCodec)
        {
            auto toForward = [](const wchar_t* w) {
                std::string s = WStringToUTF8(std::wstring(w));
                std::replace(s.begin(), s.end(), '\\', '/');
                return s;
            };
            credsJson = "{\"modelPath\":\"" + toForward(pszOvModel.m_psz)
                      + "\",\"codecPath\":\"" + toForward(pszOvCodec.m_psz) + "\"";
            if (!CheckHrNotFound(pConfigKey->GetStringValue(L"OmniVoiceLanguage", &pszOvLang)) && pszOvLang.m_psz)
                credsJson += ",\"language\":\"" + WStringToUTF8(std::wstring(pszOvLang.m_psz)) + "\"";
            if (!CheckHrNotFound(pConfigKey->GetStringValue(L"OmniVoiceInstruct", &pszOvInstruct)) && pszOvInstruct.m_psz)
                credsJson += ",\"instruct\":\"" + WStringToUTF8(std::wstring(pszOvInstruct.m_psz)) + "\"";
            // numSteps / seed are stored as string values (ISpDataKey is string-only)
            CSpDynamicString pszOvSteps, pszOvSeed;
            if (!CheckHrNotFound(pConfigKey->GetStringValue(L"OmniVoiceNumSteps", &pszOvSteps)) && pszOvSteps.m_psz)
            {
                try { credsJson += ",\"numSteps\":" + std::to_string(std::stoul(WStringToUTF8(std::wstring(pszOvSteps.m_psz)))); }
                catch (...) { /* non-numeric — omit */ }
            }
            if (!CheckHrNotFound(pConfigKey->GetStringValue(L"OmniVoiceSeed", &pszOvSeed)) && pszOvSeed.m_psz)
            {
                try { credsJson += ",\"seed\":" + std::to_string(std::stoul(WStringToUTF8(std::wstring(pszOvSeed.m_psz)))); }
                catch (...) { /* non-numeric — omit */ }
            }
            credsJson += "}";
            LogInfo("RustTts: omnivoice-local credentials: {}", credsJson);
        }
        else
        {
            LogWarn("RustTts: omnivoice-local voice needs OmniVoiceModelPath and OmniVoiceCodecPath");
            return false;
        }
    }
    else if (lowerType == "sherpaonnx")
    {
        // SherpaOnnx via Rust. Derive modelId and modelPath from the registry.
        // The Rust wrapper expects: modelPath=<base dir containing modelId dirs>,
        // modelId=<directory name matching the registry entry>.
        //
        // Path structures:
        //   MMS:    models/mms_eng/model.onnx          (flat — modelId = mms_eng)
        //   Kokoro: models/kokoro-en-v0_19/sub/model.onnx  (nested — modelId = kokoro-en-v0_19)
        //   Piper:  models/piper-en-amy-low/sub/file.onnx  (nested — modelId = piper-en-amy-low)
        //
        // Solution: walk up from the .onnx file to find the "models" directory,
        // then the first directory after it is the modelId.
        if (hasSherpaPath && pszSherpaModelPath.m_psz)
        {
            std::filesystem::path onnxPath(pszSherpaModelPath.m_psz);
            auto p = onnxPath.parent_path();
            while (p.has_parent_path() && p.filename() != L"models")
                p = p.parent_path();

            if (p.filename() == L"models")
            {
                auto rel = std::filesystem::relative(onnxPath.parent_path(), p);
                std::string modelId = rel.begin()->string();
                std::string basePath = p.string();
                // Registry 2026-08-10 renamed several IDs; migrate legacy
                // directory names so the wrapper's registry lookup succeeds.
                MigrateLegacySherpaModelDir(p, modelId, m_cpToken);
                std::replace(basePath.begin(), basePath.end(), '\\', '/');
                // Built with nlohmann so the reference transcript (free text:
                // quotes, newlines, non-ASCII) is escaped correctly.
                nlohmann::json sherpaCreds = {
                    {"modelId", modelId},
                    {"modelPath", basePath},
                };
                // Cloned voice (pocket-tts / zipvoice zero-shot): the token's
                // ReferenceAudio / ReferenceText values become the wrapper's
                // referenceAudio / referenceText credentials (rust-tts-wrapper
                // sherpaonnx engine). The transcript is required by zipvoice.
                CSpDynamicString pszRefAudio, pszRefText;
                if (!CheckHrNotFound(pConfigKey->GetStringValue(L"ReferenceAudio", &pszRefAudio)) && pszRefAudio.m_psz)
                {
                    std::string refAudio = WStringToUTF8(std::wstring(pszRefAudio.m_psz));
                    std::replace(refAudio.begin(), refAudio.end(), '\\', '/');
                    sherpaCreds["referenceAudio"] = refAudio;
                    if (!CheckHrNotFound(pConfigKey->GetStringValue(L"ReferenceText", &pszRefText)) && pszRefText.m_psz)
                        sherpaCreds["referenceText"] = WStringToUTF8(std::wstring(pszRefText.m_psz));
                }
                credsJson = sherpaCreds.dump();
                LogInfo("RustTts: SherpaOnnx credentials: {}", credsJson);
            }
            else
            {
                LogWarn("RustTts: Could not find 'models' directory in path: {}", onnxPath.string());
                return false;
            }
        }
        else
        {
            LogWarn("RustTts: SherpaOnnx voice has no SherpaOnnxModelPath");
            return false;
        }
    }
    else if (pszKey.m_psz && *pszKey.m_psz)
    {
        // Generic: pass apiKey
        std::string key = WStringToUTF8(std::wstring(pszKey.m_psz));
        credsJson = "{\"apiKey\":\"" + key + "\"}";
    }
    // else: no key and no branch of its own above. With a ModelId the
    // wrapper's catalogue is the credential (below); without one the wrapper
    // is asked with no credentials and says what is missing.

    // Create the RustTts engine. A token with explicit credentials opens the
    // engine with them whatever else it carries. One with only a catalogue
    // ModelId is opened through tts_create_for_model, so the wrapper resolves
    // the model's files. There is no fallback between the two: a token that
    // names a model it cannot open fails, and SAPI is told so.
    {
        m_rustTts = std::make_unique<RustTts::Engine>();
        const bool created = credsJson.empty()
            ? (catalogueModelId.empty()
                ? m_rustTts->Create(lowerType, std::string())
                : m_rustTts->CreateForModel(lowerType, catalogueModelId))
            : m_rustTts->Create(lowerType, credsJson);
        if (!created)
        {
            if (credsJson.empty() && !catalogueModelId.empty())
                LogWarn("RustTts: failed to open engine '{}' for catalogue model '{}'", lowerType, catalogueModelId);
            else
                LogWarn("RustTts: failed to create engine '{}'", lowerType);
            m_rustTts.reset();
            return false;
        }
        m_rustTtsEngineId = lowerType;
    }

    // Set voice if specified
    if (pszVoice.m_psz && *pszVoice.m_psz)
    {
        m_rustTts->SetVoice(WStringToUTF8(std::wstring(pszVoice.m_psz)));
    }

    // Register callbacks that route audio and events back to CTTSEngine.
    // The runtime calls them on the thread that synthesises: the worker thread
    // of an utterance. They add to the piece in hand; the queue carries that
    // to SAPI's thread, which alone touches the site.
    m_rustTts->SetOnAudio([this](const uint8_t* data, uint32_t len) {
        if (m_stopRequested || len == 0)
            return;
        m_piece.AddAudio(data, len);
        // A piece is held until it is complete, so that its word events can be
        // placed in step with it — except one meant to stream (the first piece
        // once there is a cushion to play) or one grown as long as the worker
        // may ever run ahead; see SynthesizeOnWorker.
        if (m_piece.HeldBytes() >= m_flushAtBytes)
            EmitPiece(false);
    });

    m_rustTts->SetOnBoundary([this](const char* word, int32_t charOffset,
                                    int32_t charLen, float startS, float /*endS*/,
                                    bool estimated) {
        // `estimated` is false when the engine measured the timing (cloud
        // provider timings) and true for estimates (sherpa-onnx, and every
        // engine without timings of its own). Where in the audio the event
        // goes follows from that: see PieceAssembler.
        if (!estimated && startS < 0)
            return;   // a measurement without its time is nothing to go by

        ULONG sapiOffset = 0;
        ULONG sapiLen = 0;
        bool emit = false;
        if (charOffset >= 0 && charLen > 0)
        {
            if (m_rustTtsUseSsml)
            {
                // SSML mode: Rust reports offsets into the built SSML
                // document; map them back to SAPI source offsets.
                ULONG ssmlOffset = static_cast<ULONG>(charOffset);
                sapiLen = static_cast<ULONG>(charLen);
                MapTextOffset(ssmlOffset, sapiLen);
                sapiOffset = ssmlOffset;
            }
            else
            {
                // Plain-text mode: offsets index the piece, which begins at
                // m_pieceStart in the text of the utterance.
                size_t at = m_pieceStart + static_cast<size_t>(charOffset);
                size_t len = static_cast<size_t>(charLen);
                // The place reported must hold the word. When it does not — a
                // provider's offsets run on past a comma — the word is taken
                // where it is, a few characters on, so that what the event
                // points at is the word and not the space before it.
                if (word && *word)
                {
                    const std::wstring wordW = UTF8ToWString(word);
                    const std::wstring& text = m_plainSpeakText;
                    if (at > text.size() || at + len > text.size() || text.compare(at, len, wordW) != 0)
                    {
                        const size_t from = at > m_pieceStart + 4 ? at - 4 : m_pieceStart;
                        const size_t found = text.find(wordW, from);
                        if (found != std::wstring::npos && found <= at + 16)
                        {
                            at = found;
                            len = wordW.size();
                        }
                    }
                }
                sapiOffset = TranslateOffset(static_cast<ULONG>(at));
                sapiLen = static_cast<ULONG>(len);
            }
            emit = true;
        }
        else if (word && *word && !m_plainSpeakText.empty())
        {
            // The engine reports no usable source coordinates (qwen3-local
            // and omnivoice-local send -1/-1 in rust-tts-wrapper <= 1.16 and
            // 0/0 in >= 1.17) but carries the word text: recover the position
            // by locating it in the plain text we sent (monotonic scan, so
            // repeated words advance).
            //
            // Degenerate events (position 0 / length 0) are NOT emitted:
            // System.Speech's OnSpeakProgress does substring math on them
            // on its async worker and crashed .NET hosts (Grid 3,
            // ArgumentOutOfRangeException length -1) a few seconds after
            // speech ended.
            std::wstring wordW = UTF8ToWString(word);
            auto found = m_plainSpeakText.find(wordW, m_boundarySearchPos);
            if (found != std::wstring::npos)
            {
                ULONG plainOff = static_cast<ULONG>(found);
                sapiOffset = TranslateOffset(plainOff);
                sapiLen = static_cast<ULONG>(wordW.size());
                m_boundarySearchPos = found + wordW.size();
                emit = true;
            }
        }
        // charLen <= 0 with a valid offset, or an unmatchable word: no
        // event. Losing one highlight tick beats crashing the host.

        if (!emit)
        {
            LogInfo("RustTts boundary (no anchor, dropped): word='{}' startS={:.3f}",
                    word ? word : "(null)", startS);
            return;
        }

        // startS is the runtime's own figure for the word: a provider's
        // measurement, or an estimate that assumes 150 words a minute.
        LogInfo("RustTts boundary: word='{}' plainOffset={} sapiOffset={} len={} startS={:.3f} after={} {}",
                word ? word : "(null)", charOffset, sapiOffset, sapiLen, startS,
                static_cast<ULONGLONG>(m_piece.Bytes()),
                estimated ? "estimated" : "measured");

        SPEVENT ev;
        ZeroMemory(&ev, sizeof(ev));
        ev.eEventId = SPEI_WORD_BOUNDARY;
        ev.elParamType = SPET_LPARAM_IS_UNDEFINED;
        ev.lParam = static_cast<LPARAM>(sapiOffset);
        ev.wParam = static_cast<WPARAM>(sapiLen);
        m_piece.AddEvent(ev, startS, estimated);
    });

    // Engines that fire mark callbacks (qwen3-local, cloud engines with SSML
    // marks) deliver them as real SPEI_TTS_BOOKMARK events and retire the
    // matching simulated ones.
    m_rustTts->SetOnMark([this](const char* name, int32_t charOffset,
                                float startS, float /*endS*/) {
        if (startS < 0 || !name)
            return;

        std::wstring nameW = UTF8ToWString(name);
        ULONG sapiOffset = 0;
        if (charOffset >= 0 && m_rustTtsUseSsml)
        {
            ULONG ssmlOffset = static_cast<ULONG>(charOffset);
            ULONG len = 0;
            MapTextOffset(ssmlOffset, len);
            sapiOffset = ssmlOffset;
        }

        LogInfo("RustTts mark: name='{}' sapiOffset={} startS={:.3f}", name, sapiOffset, startS);

        // A real mark supersedes any queued simulation for the same name.
        for (size_t i = m_bookmarkIndex; i < m_bookmarks.size(); ++i)
        {
            if (m_bookmarks[i].name == nameW)
            {
                m_bookmarkIndex = i + 1;
                break;
            }
        }

        // SPET_LPARAM_IS_STRING events are NOT copied by SAPI: the string
        // must outlive the client's event pump (which runs AFTER Speak
        // returns). A stack local here crashed the host app the moment it
        // processed the queued bookmark — keep names in a deque (stable
        // references) that is cleared at the start of the next utterance.
        m_markEventNames.emplace_back(std::move(nameW));
        SPEVENT ev;
        ZeroMemory(&ev, sizeof(ev));
        ev.eEventId = SPEI_TTS_BOOKMARK;
        ev.elParamType = SPET_LPARAM_IS_STRING;
        ev.lParam = reinterpret_cast<LPARAM>(m_markEventNames.back().c_str());
        ev.wParam = _wtol(m_markEventNames.back().c_str());
        m_piece.AddEvent(ev, startS, false);
    });

    m_rustTts->SetOnViseme([this](int32_t visemeId, float offsetS) {
        if (offsetS < 0)
            return;
        SPEVENT ev;
        ZeroMemory(&ev, sizeof(ev));
        ev.eEventId = SPEI_VISEME;
        ev.elParamType = SPET_LPARAM_IS_UNDEFINED;
        ev.wParam = 0;
        // Cognitive Speech uses the same viseme ID values as SAPI
        ev.lParam = MAKELONG(visemeId, 0);
        m_piece.AddEvent(ev, offsetS, false);
    });

    m_rustTts->SetOnError([](const char* msg) {
        LogErr("RustTts engine error: {}", msg ? msg : "(null)");
    });

    m_onlineVoiceName = pszVoice.m_psz ? pszVoice.m_psz : L"";
    // SSML mode is opt-in per engine; today every engine synthesizes plain
    // text and lets the wrapper build markup internally (inline SSML still
    // reaches tts_speak_ssml via the PUA sentinel path in Speak()).
    LogInfo("RustTts voice created: {} (engine '{}') / {}", engineType,
            m_rustTtsEngineId,
            pszVoice.m_psz ? pszVoice.m_psz : L"(default)");
    return true;
}

// Returns the trailing silence (zero) wave data length, in bytes
template <typename SampleType>
static size_t GetTrailingSilenceLengthMono(BYTE* waveData, size_t length)
{
    constexpr size_t bytesPerSample = sizeof(SampleType);
    if (length < bytesPerSample)
        return 0;

    // Check each sample in reverse order
    BYTE* p = waveData + (length - (length % bytesPerSample));
    SampleType smp;
    do
    {
        p -= bytesPerSample;
        memcpy(&smp, p, bytesPerSample);
        // this sample is non-zero, so the trailing silence starts at the next sample
        if (smp != SampleType())
            return length - (p - waveData) - bytesPerSample;
    } while (p != waveData);

    // The whole data block is silence
    return length;
}

int CTTSEngine::OnAudioData(uint8_t* data, uint32_t len)
{
    std::lock_guard lock(m_outputSiteMutex);
    if (!m_pOutputSite)
    {
        LogWarn("Speak: Audio write with invalid OutputSite, ignored");
        return len; // ignore the data
    }

    ULONG written = 0;

    if (m_onlineDelayOptimization)
    {
        if (!m_compensatedSilenceWritten)
        {
            DWORD currentTicks = _GetTickCount();
            DWORD passedMs = currentTicks - m_thisSpeakStartedTicks;  // delay of this connection
            LogDebug("Speak: Connection delay: {}ms", passedMs);
            // Speak() usually returns before the audio finishes.
            // Therefore, if the previous Speak() ends no more than 5 seconds ago,
            // we will compensate for the full silence duration
            if (m_lastSpeakCompletedTicks != 0 && currentTicks - m_lastSpeakCompletedTicks < 5000)
            {
                // Compensate for the previous removed trailing silence
                DWORD silenceMs = m_lastSilentBytes / nWaveBytesPerMSec;  // last slience duration
                m_compensatedSilentBytes = silenceMs > passedMs ? (silenceMs - passedMs) * nWaveBytesPerMSec : 0;

                if (m_compensatedSilentBytes != 0)
                {
                    LogDebug("Speak: Compensate for the previous trailing {}ms silence", silenceMs - passedMs);
                    // Write the compensated silence
                    auto mem = std::make_unique<BYTE[]>(m_compensatedSilentBytes);  // zeroed mem
                    m_pOutputSite->Write(mem.get(), m_compensatedSilentBytes, &written);
                }
            }
            m_lastSilentBytes = 0;
            m_compensatedSilenceWritten = true;
        }

        // assume 16bit mono
        ULONG silentBytes = (ULONG)GetTrailingSilenceLengthMono<USHORT>(data, len);
        if (silentBytes == len)
        {
            // This chunk is completely silent
            // Hold the silence data for no more than a second
            if (m_lastSilentBytes < nWaveBytesPerMSec * 1000)
            {
                // Hold and accumulate the silence length
                m_lastSilentBytes += silentBytes;
                return len;
            }
            // Over a second of contiguous silence held already. Flush what is
            // held and deliver this chunk in full instead of holding it (and
            // instead of the len - m_lastSilentBytes ULONG underflow below,
            // which progressive/streamed chunks can now reach because the
            // wrapper delivers audio incrementally rather than in one buffer).
            if (m_lastSilentBytes != 0)
            {
                auto mem = std::make_unique<BYTE[]>(m_lastSilentBytes);  // zeroed mem
                m_pOutputSite->Write(mem.get(), m_lastSilentBytes, &written);
            }
            m_lastSilentBytes = 0;
        }
        else
        {
            // This chunk is not completely silent, so send the previous silent data
            if (m_lastSilentBytes != 0)
            {
                auto mem = std::make_unique<BYTE[]>(m_lastSilentBytes);  // zeroed mem
                m_pOutputSite->Write(mem.get(), m_lastSilentBytes, &written);
            }
            m_lastSilentBytes = silentBytes;
        }
    }

    HRESULT hr = m_pOutputSite->Write(data, len - m_lastSilentBytes, &written);

    // Assumes that the data can be either entirely written or not written at all
    // because some implementations do not set the written bytes correctly
    if (SUCCEEDED(hr))
        return len;
    else
    {
        if (logger.should_log(spdlog::level::debug))
            LogDebug("Speak: Could not write {} bytes of audio data, {}", len, std::system_error(hr, sapi_category()));
        return 0;
    }
}
void CTTSEngine::AppendTextFragToSsml(const SPVTEXTFRAG* pTextFrag)
{
    // entities are converted to characters before passing in, so we have to convert it back to XML
    // these entities are processed: &lt;&gt;&amp;&quot;&apos;

    LPCWSTR pEnd = pTextFrag->pTextStart + pTextFrag->ulTextLen;
    m_ssml.reserve(m_ssml.size() + pTextFrag->ulTextLen);

    for (LPCWSTR pCh = pTextFrag->pTextStart; pCh != pEnd && *pCh; pCh++)
    {
        switch (*pCh)
        {
        case '<': m_ssml.append(L"&lt;"); break;
        case '>': m_ssml.append(L"&gt;"); break;
        case '&': m_ssml.append(L"&amp;"); break;
        case '"': m_ssml.append(L"&quot;"); break;
        case '\'': m_ssml.append(L"&apos;"); break;
        default: m_ssml.push_back(*pCh); continue;
        }

        // match the next character in SAPI text with the character after the inserted entity in SSML text
        m_offsetMappings.emplace_back(pTextFrag->ulTextSrcOffset + (ULONG)(pCh - pTextFrag->pTextStart) + 1, (ULONG)m_ssml.size());
    }
}

void CTTSEngine::AppendPhonemesToSsml(const SPPHONEID* pPhoneIds)
{
    WCHAR phoneme[SP_MAX_PRON_LENGTH * 8];
    HRESULT hr = m_phoneConverter->IdToPhone(pPhoneIds, phoneme);
    if (FAILED(hr))
        return;

    for (LPCWSTR pCh = phoneme; *pCh; pCh++)
    {
        switch (*pCh)
        {
        case '<': m_ssml.append(L"&lt;"); break;
        case '>': m_ssml.append(L"&gt;"); break;
        case '&': m_ssml.append(L"&amp;"); break;
        case '"': m_ssml.append(L"&quot;"); break;
        case '\'': m_ssml.append(L"&apos;"); break;
        default: m_ssml.push_back(*pCh); break;
        }
    }
}

void CTTSEngine::AppendSAPIContextToSsml(const SPVCONTEXT& context)
{
    // map <context id='xxx'>...</context>
    // to <say-as interpret-as='xxx' format='xxx'>...</say-as>

    m_ssml.append(L"<say-as interpret-as='");

    std::wstring_view cat = context.pCategory;

    // standard: 'date_xxx'
    // when parsed from SSML, 'date:xxx' is used when format isn't standard
    if (EqualsIgnoreCase(cat.substr(0, 4), L"date")
        && (cat[4] == '_' || cat[4] == ':')) 
    {
        // <context id='date_dmy'> to <say-as interpret-as='date' format='dmy'>
        m_ssml.append(L"date' format='");
        auto fmt = cat.substr(5);
        if (EqualsIgnoreCase(fmt, L"year"))
            m_ssml.push_back('y');
        else
            m_ssml.append(fmt);
    }
    else if (EqualsIgnoreCase(cat, L"number_cardinal"))
        m_ssml.append(L"cardinal");
    else if (EqualsIgnoreCase(cat, L"number_fraction"))
        m_ssml.append(L"fraction");
    else if (EqualsIgnoreCase(cat, L"phone_number"))
        m_ssml.append(L"telephone");
    else
        m_ssml.append(cat); // other category IDs are passed as-is

    m_ssml.append(L"'>");
}

// Returns whether we need a space between the existing SSML and the text to be appended.
static bool NeedAddingSpace(std::wstring_view ssmlBefore, std::wstring_view strAfter)
{
    // Different text fragments belongs to different words.
    // Sometimes XML parsing removes leading & trailing spaces,
    // and we have to add it back between fragments,
    // so words in adjacent fragments don't merge together.
    // XML tags themselves can also separate words,
    // so if there's already an XML tag, spaces are not needed.

    if (strAfter.empty())  // Nothing is being appended
        return false;

    wchar_t chBefore = ssmlBefore.back();
    if (chBefore == L'>')  // An XML tag just ended (common case), no space needed
        return false;
    if (iswspace(chBefore))  // already a space
        return false;
    if (chBefore < 128)  // assume other ASCII characters are English and a space is needed
        return true;
    
    wchar_t chAfter = strAfter.front();
    if (iswspace(chAfter))  // already a space
        return false;
    if (chAfter < 128)  // assume other ASCII characters are English and a space is needed
        return true;

    // None of them are English characters, so check their types
    WORD wTypeBefore = 0, wTypeAfter = 0;
    GetStringTypeW(CT_CTYPE3, &chBefore, 1, &wTypeBefore);
    GetStringTypeW(CT_CTYPE3, &chAfter, 1, &wTypeAfter);

    // Check if both characters are one of: ideographs (e.g. Chinese), Japanese Katakanas or Hiraganas
    // If so, no space needed.
    // We do this check because Chinese voices add extra pauses during speaking when you add extra spaces.
    if ((wTypeBefore & wTypeAfter) & (C3_IDEOGRAPH | C3_KATAKANA | C3_HIRAGANA))
        return false;

    return true;
}

static std::wstring_view GetXMLTagName(const std::wstring& tag)
{
    // from the first non-space character after the first '<',
    // to the first space character after that
    auto begin = std::find_if_not(tag.begin() + 1, tag.end() - 1, iswspace);
    auto end = std::find_if(begin, tag.end() - 1, iswspace); // find the first space until the last '>'

    return std::wstring_view(begin, end);
}

static std::wstring_view GetXMLClosingTagName(std::wstring_view tag)
{
    // from the first non-space character after the first '/',
    // to the first space character after that
    auto slash = std::find(tag.begin() + 1, tag.end() - 1, L'/');
    auto begin = std::find_if_not(slash + 1, tag.end() - 1, iswspace);
    auto end = std::find_if(begin, tag.end() - 1, iswspace); // find the first space until the last '>'

    return std::wstring_view(begin, end);
}

static bool IsXMLClosingTag(std::wstring_view tag)  // </xxx>
{
    if (tag.size() < 4) return false;  // malformed
    auto it = std::find_if_not(tag.begin() + 1, tag.end() - 1, iswspace);
    return it != tag.end() - 1 && *it == L'/';
}

static bool IsXMLSelfClosingTag(std::wstring_view tag)  // <xxx/>
{
    if (tag.size() < 4) return false;  // malformed
    auto it = std::find_if_not(tag.rbegin() + 1, tag.rend() - 1, iswspace);
    return it != tag.rend() - 1 && *it == L'/';
}

// returns false if no actual text will be spoken
bool CTTSEngine::BuildSSML(const SPVTEXTFRAG* pTextFragList)
{
    m_ssml.assign(L"<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xmlns:mstts='http://www.w3.org/2001/mstts' xml:lang='");
    m_ssml.append(m_localeName);
    m_ssml.append(L"'>");

    USHORT mainVolume;
    if (FAILED(m_pOutputSite->GetVolume(&mainVolume)))
        mainVolume = 100;
    long mainRate;
    if (FAILED(m_pOutputSite->GetRate(&mainRate)))
        mainRate = 0;

    bool isInProsodyTag = false, isInEmphasisTag = false, isInSayAsTag = false;

    // A list of currently open custom XML tags from SPVA_ParseUnknownTag.
    // We keep a list so that we can close and reopen the tags when appropriate.
    std::vector<std::wstring> customTags;
    bool isInCustomTags = false;

    // Edge online voices only support a limited subset of SSML
    bool isEdgeVoice = m_isEdgeVoice;
    // Edge voices do not allow more than two prosody tags (changes).
    int prosodyCount = 0;

    // Some clients send Speak requests with no text, only bookmarks,
    // supposedly to track positions.
    // This will add some delay when using online voices,
    // so we track if there's actually text to be spoken.
    bool hasText = false;

    m_offsetMappings.clear();
    m_mappingIndex = 0;

    m_bookmarks.clear();
    m_bookmarkIndex = 0;

    ULONG lastSAPIOffset = 0;

    // online voices requires a <voice> tag, even after calling SetSpeechSynthesisVoiceName
    if (!m_onlineVoiceName.empty())
    {
        m_ssml.append(L"<voice name='");
        m_ssml.append(m_onlineVoiceName);
        m_ssml.append(L"'>");
    }

    constexpr auto IsSpeakableEdgeFrag = [](const SPVTEXTFRAG* pTextFrag)
        {
            auto action = pTextFrag->State.eAction;
            return action == SPVA_Speak || action == SPVA_SpellOut || action == SPVA_Pronounce;
        };

    for (auto pTextFrag = pTextFragList; pTextFrag; pTextFrag = pTextFrag->pNext)
    {
        if (pTextFrag->State.eAction != SPVA_Bookmark && pTextFrag->ulTextLen != 0)
            hasText = true;

        // tag structure: <prosody><emphasis><custom-tags...><say-as></say-as></custom-tags...></emphasis></prosody>
        // <say-as> cannot contain tags

        if (!isInProsodyTag
            // avoid introducing empty prosody tags for non-speakable fragments
            && (!isEdgeVoice || IsSpeakableEdgeFrag(pTextFrag))
            )
        {
            USHORT volume = (USHORT)std::clamp(mainVolume * pTextFrag->State.Volume / 100, 0UL, 100UL);
            long rate = std::clamp(mainRate + pTextFrag->State.RateAdj, -10L, 10L);
            long pitch = std::clamp(pTextFrag->State.PitchAdj.MiddleAdj, -10L, 10L);

            if (volume != 100 || rate != 0 || pitch != 0) // if not default value, add a prosody tag
            {
                prosodyCount++;
                m_ssml.append(L"<prosody");
                if (volume != 100)
                {
                    m_ssml.append(L" volume='");
                    m_ssml.append(std::to_wstring(volume - 100)); // 0~100 => -100%~0%
                    m_ssml.append(L"%'");
                }
                if (rate != 0)
                {
                    m_ssml.append(L" rate='");
                    m_ssml.append(std::to_wstring(rate >= 0 ? rate * 20 : rate * 20 / 3)); // -10~10 => -(2/3)~+200%
                    m_ssml.append(L"%'");
                }
                if (pitch != 0)
                {
                    m_ssml.append(L" pitch='");
                    m_ssml.append(std::to_wstring(pitch * 5)); // -10~10 => -50%~+50%
                    m_ssml.append(L"%'");
                }
                m_ssml.push_back('>');
                isInProsodyTag = true;
            }
        }

        if (!isInEmphasisTag && pTextFrag->State.EmphAdj && !isEdgeVoice)
        {
            m_ssml.append(L"<emphasis>"); // (not supported by offline TTS)
            isInEmphasisTag = true;
        }

        // reopen all custom tags
        if (!isInCustomTags)
        {
            for (const auto& customTag : customTags)
                m_ssml.append(customTag);
            isInCustomTags = true;
        }

        // NOTE: <say-as> tag cannot contain child tags.
        // if eAction is not Speak, a child tag will be added, which is incompatible with <say-as>
        // so only add <say-as> when eAction is Speak
        if (!isInSayAsTag && pTextFrag->State.Context.pCategory
            && pTextFrag->State.eAction == SPVA_Speak
            && !isEdgeVoice)
        {
            // map <context id='xxx'>...</context>
            // to <say-as interpret-as='xxx' format='xxx'>...</say-as>
            AppendSAPIContextToSsml(pTextFrag->State.Context);
            isInSayAsTag = true;
        }

        if (isEdgeVoice)
        {
            // Edge online voices only support some SSML tags
            // SSML that contains unrecognized tags will be rejected by the server
            // so we only keep the text that can be processed, and ignore the XML tags around it
            switch (pTextFrag->State.eAction)
            {
            case SPVA_Speak:
            case SPVA_SpellOut:
            case SPVA_Pronounce:
                if (NeedAddingSpace(m_ssml, std::wstring_view(pTextFrag->pTextStart, pTextFrag->ulTextLen)))
                    m_ssml.push_back(L' ');
                m_offsetMappings.emplace_back(pTextFrag->ulTextSrcOffset, (ULONG)m_ssml.size());
                AppendTextFragToSsml(pTextFrag);
                m_offsetMappings.emplace_back(pTextFrag->ulTextSrcOffset + pTextFrag->ulTextLen, (ULONG)m_ssml.size());
                lastSAPIOffset = pTextFrag->ulTextSrcOffset + pTextFrag->ulTextLen;
                break;

            case SPVA_Bookmark:
                // mark the position before this bookmark
                m_offsetMappings.emplace_back(lastSAPIOffset, (ULONG)m_ssml.size());
                // keep track of every bookmark, so we can simulate bookmark events later
                m_bookmarks.emplace_back(pTextFrag->ulTextSrcOffset, std::wstring(pTextFrag->pTextStart, pTextFrag->ulTextLen));
                break;
            }
        }
        else
        {
            switch (pTextFrag->State.eAction)
            {
            case SPVA_Speak:
                if (NeedAddingSpace(m_ssml, std::wstring_view(pTextFrag->pTextStart, pTextFrag->ulTextLen)))
                    m_ssml.push_back(L' ');
                m_offsetMappings.emplace_back(pTextFrag->ulTextSrcOffset, (ULONG)m_ssml.size());
                AppendTextFragToSsml(pTextFrag);
                m_offsetMappings.emplace_back(pTextFrag->ulTextSrcOffset + pTextFrag->ulTextLen, (ULONG)m_ssml.size());
                break;

            case SPVA_Silence: // insert a <break time='xxms'/> (not supported by offline TTS)
                m_ssml.append(L"<break time='");
                m_ssml.append(std::to_wstring(pTextFrag->State.SilenceMSecs));
                m_ssml.append(L"ms'/>");
                break;

            case SPVA_Bookmark: // insert a <bookmark mark='xx'/>
                m_ssml.append(L"<bookmark mark='");
                AppendTextFragToSsml(pTextFrag);
                m_ssml.append(L"'/>");
                // keep track of every bookmark, so when there's no text, we can simulate bookmark events instead
                m_bookmarks.emplace_back(pTextFrag->ulTextSrcOffset, std::wstring(pTextFrag->pTextStart, pTextFrag->ulTextLen));
                break;

            case SPVA_SpellOut: // insert a <say-as interpret-as='characters'>...</say-as>
                m_ssml.append(L"<say-as interpret-as='characters'>");
                m_offsetMappings.emplace_back(pTextFrag->ulTextSrcOffset, (ULONG)m_ssml.size());
                AppendTextFragToSsml(pTextFrag);
                m_offsetMappings.emplace_back(pTextFrag->ulTextSrcOffset + pTextFrag->ulTextLen, (ULONG)m_ssml.size());
                m_ssml.append(L"</say-as>");
                break;

            case SPVA_Pronounce: // insert a <phoneme alphabet='sapi' ph='xx'>...</phoneme>
                m_ssml.append(L"<phoneme alphabet='sapi' ph='");
                AppendPhonemesToSsml(pTextFrag->State.pPhoneIds);
                m_ssml.append(L"'>");
                m_offsetMappings.emplace_back(pTextFrag->ulTextSrcOffset, (ULONG)m_ssml.size());
                AppendTextFragToSsml(pTextFrag);
                m_offsetMappings.emplace_back(pTextFrag->ulTextSrcOffset + pTextFrag->ulTextLen, (ULONG)m_ssml.size());
                m_ssml.append(L"</phoneme>");
                break;

            case SPVA_ParseUnknownTag: // insert it into SSML as-is
            {
                // The string should always start with '<' and end with '>',
                // and may contain trailing spaces,
                // but no further warranty is given, as SAPI does no further check.
                // So the actual XML tag might be malformed.

                std::wstring_view tag(pTextFrag->pTextStart, pTextFrag->ulTextLen);
                // trim spaces
                tag.remove_prefix(tag.find('<'));
                tag.remove_suffix(tag.size() - tag.rfind(L'>') - 1);

                if (IsXMLSelfClosingTag(tag))
                {
                    m_ssml.append(pTextFrag->pTextStart, pTextFrag->ulTextLen);
                }
                else if (IsXMLClosingTag(tag))
                {
                    std::wstring_view tagName = GetXMLClosingTagName(tag);

                    auto tagToClose = std::find_if(customTags.rbegin(), customTags.rend(),
                        [tagName](const std::wstring& tag)
                        { return EqualsIgnoreCase(GetXMLTagName(tag), tagName); });

                    // if there's no matching opening tag, ignore this closing tag
                    if (tagToClose != customTags.rend())
                    {
                        if (tagToClose != customTags.rbegin())
                        {
                            LogWarn("Speak: XML tag '{}' closed in the wrong order", tag);
                            // close all previous unclosed tags in reverse order
                            for (auto it = customTags.rbegin(); it != tagToClose; ++it)
                            {
                                m_ssml.append(L"</");
                                m_ssml.append(GetXMLTagName(*it));
                                m_ssml.push_back(L'>');
                            }
                        }
                        m_ssml.append(pTextFrag->pTextStart, pTextFrag->ulTextLen);
                        customTags.erase(tagToClose.base() - 1, customTags.end());  // remove from tag list
                    }
                    else
                    {
                        LogWarn("Speak: Unmatched closing tag '{}', ignored", tag);
                    }
                }
                else if (pTextFrag->ulTextLen >= 3) // opening tag
                {
                    m_ssml.append(pTextFrag->pTextStart, pTextFrag->ulTextLen);
                    customTags.emplace_back(pTextFrag->pTextStart, pTextFrag->ulTextLen);  // add to tag list
                }
                else
                {
                    LogWarn("Speak: Malformed XML tag '{}', ignored", tag);
                }

                break;
            }
            }
        }

        int preserveTagLevel = 0;
        auto pNextTextFrag = pTextFrag->pNext;

        if (isEdgeVoice)
        {
            // skip fragments that are ignored for Edge voices
            // to avoid introducing empty prosody tags
            for (; pNextTextFrag; pNextTextFrag = pNextTextFrag->pNext)
            {
                if (IsSpeakableEdgeFrag(pNextTextFrag))
                    break;
            }
        }

        if (pNextTextFrag)
        {
            auto& curState = pTextFrag->State;
            auto& nextState = pNextTextFrag->State;

            bool sameProsody = (curState.Volume == nextState.Volume
                && curState.RateAdj == nextState.RateAdj
                && curState.PitchAdj.MiddleAdj == nextState.PitchAdj.MiddleAdj);

			if (sameProsody || (isEdgeVoice && prosodyCount >= 2))
			{
                if (!sameProsody && isEdgeVoice)
                    LogWarn("Speak: Edge voices do not support more than two prosody tags. Some prosody changes may be lost.");

                preserveTagLevel = 1; // if prosody is the same, no need to close it

                if (curState.EmphAdj == nextState.EmphAdj)
                {
                    preserveTagLevel = 2; // if emphasis is the same, no need to close it

                    if ((curState.Context.pCategory == nextState.Context.pCategory ||
                        (curState.Context.pCategory && nextState.Context.pCategory
                            && _wcsicmp(curState.Context.pCategory, nextState.Context.pCategory) == 0))
                        && nextState.eAction == SPVA_Speak)
                    {
                        // if context is the same, and the next fragment is still Speak, no need to close it
                        // if the next fragment isn't Speak, a child tag will be added, and we should close <say-as>
                        preserveTagLevel = 3;
                    }
                }
            }
        }

        // close tags
        if (isInSayAsTag && preserveTagLevel < 3)
        {
            m_ssml.append(L"</say-as>");
            isInSayAsTag = false;
        }
        if (isInCustomTags && preserveTagLevel < 2)
        {
            // close all custom tags in reverse order
            for (auto it = customTags.rbegin(); it != customTags.rend(); ++it)
            {
                m_ssml.append(L"</");
                m_ssml.append(GetXMLTagName(*it));
                m_ssml.push_back(L'>');
            }
            isInCustomTags = false;
        }
        if (isInEmphasisTag && preserveTagLevel < 2)
        {
            m_ssml.append(L"</emphasis>");
            isInEmphasisTag = false;
        }
        if (isInProsodyTag && preserveTagLevel < 1)
        {
            m_ssml.append(L"</prosody>");
            isInProsodyTag = false;
        }
    }

    if (!m_onlineVoiceName.empty())
    {
        m_ssml.append(L"</voice>");
    }

    m_ssml.append(L"</speak>");

    return hasText;
}

std::wstring CTTSEngine::StripSSML(const std::wstring& ssml)
{
    // Simple SSML stripper - removes tags but keeps text content
    // For production, consider using a proper XML parser

    std::wstring result;
    result.reserve(ssml.size());

    bool inTag = false;
    bool inComment = false;

    for (size_t i = 0; i < ssml.size(); ++i)
    {
        if (inComment)
        {
            if (i + 2 < ssml.size() && ssml[i] == L'-' && ssml[i + 1] == L'-' && ssml[i + 2] == L'>')
            {
                inComment = false;
                i += 2;
            }
            continue;
        }

        if (ssml[i] == L'<')
        {
            // Check for comment start
            if (i + 3 < ssml.size() && ssml[i + 1] == L'!' && ssml[i + 2] == L'-' && ssml[i + 3] == L'-')
            {
                inComment = true;
                i += 3;
                continue;
            }
            inTag = true;
            continue;
        }

        if (ssml[i] == L'>')
        {
            inTag = false;
            continue;
        }

        if (!inTag)
        {
            // Decode common XML entities
            if (ssml[i] == L'&')
            {
                if (ssml.substr(i, 4) == L"&lt;")
                {
                    result += L'<';
                    i += 3;
                }
                else if (ssml.substr(i, 4) == L"&gt;")
                {
                    result += L'>';
                    i += 3;
                }
                else if (ssml.substr(i, 5) == L"&amp;")
                {
                    result += L'&';
                    i += 4;
                }
                else if (ssml.substr(i, 6) == L"&quot;")
                {
                    result += L'"';
                    i += 5;
                }
                else if (ssml.substr(i, 6) == L"&apos;")
                {
                    result += L'\'';
                    i += 5;
                }
                else
                {
                    result += ssml[i];
                }
            }
            else
            {
                result += ssml[i];
            }
        }
    }

    // Trim whitespace
    size_t start = result.find_first_not_of(L" \t\n\r");
    if (start == std::wstring::npos)
        return L"";

    size_t end = result.find_last_not_of(L" \t\n\r");
    return result.substr(start, end - start + 1);
}

void CTTSEngine::FinishSimulatingBookmarkEvents(ULONGLONG streamOffset)
{
    const auto size = m_bookmarks.size();
    SPEVENT ev = { 0 };
    ev.ullAudioStreamOffset = streamOffset;
    ev.eEventId = SPEI_TTS_BOOKMARK;
    ev.elParamType = SPET_LPARAM_IS_STRING;
    for (auto i = m_bookmarkIndex; i < size; i++)
    {
        auto& bookmark = m_bookmarks[i];
        ev.lParam = reinterpret_cast<LPARAM>(bookmark.name.c_str());
        ev.wParam = _wtol(bookmark.name.c_str());
        m_pOutputSite->AddEvents(&ev, 1);
    }
}

// Convert offset and length in SSML text to those in SAPI text
void CTTSEngine::MapTextOffset(ULONG& ulSSMLOffset, ULONG& ulTextLen)
{
    if (m_offsetMappings.empty())
        return;

    ULONG endOffset = ulSSMLOffset + ulTextLen;
    const auto size = m_offsetMappings.size();

    // all mapping pairs in m_offsetMappings go from low offset to high offset,
    // so we just move the index forward as the speaking progresses
    // but if index goes beyond border, or the current offset surpasses the actual offset, reset index to 0
    if (m_mappingIndex >= size || m_offsetMappings[m_mappingIndex].ulSSMLTextOffset > ulSSMLOffset)
        m_mappingIndex = 0;

    // if we surpass the next offset, move forward, until the actual offset is between current and next
    // if there are multiple items with the same SSML offset, this will find the last item
    while (m_mappingIndex + 1 < size && ulSSMLOffset >= m_offsetMappings[m_mappingIndex + 1].ulSSMLTextOffset)
        m_mappingIndex++;

    const auto& mapping = m_offsetMappings[m_mappingIndex];
    // the same parameter is used for input & output
    auto& ulSAPIOffset = ulSSMLOffset;
    // if offset falls below zero, set it to zero
    if (mapping.ulSSMLTextOffset > mapping.ulSAPITextOffset && ulSSMLOffset < mapping.ulSSMLTextOffset - mapping.ulSAPITextOffset)
        ulSAPIOffset = 0;
    else
        ulSAPIOffset = ulSSMLOffset - mapping.ulSSMLTextOffset + mapping.ulSAPITextOffset;

    // if the end position (ulSSMLOffset + ulTextLen) also get remapped
    // (for example when '&' becomes '&amp;')
    // adjust ulTextLen as well
    // first find which range the end position is in, just like the above
    auto index = m_mappingIndex;
    while (index + 1 < size && endOffset >= m_offsetMappings[index + 1].ulSSMLTextOffset)
        index++;

    // If there are multiple items with the same SSML offset, go backwards and choose the first item.
    // This is because when simulating bookmark events for Edge voices,
    // the bookmark itself does not appear in the SSML text, only in the SAPI text,
    // so the same SSML offset will be paired with both the beginning and the end of the bookmark tag.
    // 
    // When mapping the starting offset, we need the last pair;
    // and when mapping the end offset, we need the first pair,
    // so that we can exclude the bookmark tag in boundary events.
    // 
    // However, if the bookmark tag is inside a word,
    // as Edge voices know nothing about bookmarks, they will still assume it's a whole word,
    // so we have to include the bookmark tag in the word.
    // Use the end offset of SAPI text to determine if the bookmark is inside the word.
    auto endSAPIOffset = ulSAPIOffset + ulTextLen;
    while (index > 0
        && m_offsetMappings[index - 1].ulSSMLTextOffset == m_offsetMappings[index].ulSSMLTextOffset  // previous same offset
        && m_offsetMappings[index - 1].ulSAPITextOffset >= endSAPIOffset  // previous not inside the word
        )
        index--;
    if (index <= m_mappingIndex)
        return;

    const auto& endMapping = m_offsetMappings[index];
    endOffset = endOffset - endMapping.ulSSMLTextOffset + endMapping.ulSAPITextOffset;
    ulTextLen = endOffset - ulSSMLOffset;
}

// Checks the result from speech operation, and throws if error happened
