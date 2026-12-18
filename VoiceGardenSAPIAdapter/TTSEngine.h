// TTSEngine.h: CTTSEngine 的声明

#pragma once
#include "resource.h"

#include "pch.h"
#include <deque>
#include <thread>
#include "Logger.h"
#include "SapiException.h"

#include "RustTts/RustTtsEngine.h"
#include "SynthesisPipeline.h"
#include "VoiceGardenSAPIAdapter_i.h"


#if defined(_WIN32_WCE) && !defined(_CE_DCOM) && !defined(_CE_ALLOW_SINGLE_THREADED_OBJECTS_IN_MTA)
#error "Windows CE 平台(如不提供完全 DCOM 支持的 Windows Mobile 平台)上无法正确支持单线程 COM 对象。定义 _CE_ALLOW_SINGLE_THREADED_OBJECTS_IN_MTA 可强制 ATL 支持创建单线程 COM 对象实现并允许使用其单线程 COM 对象实现。rgs 文件中的线程模型已被设置为“Free”，原因是该模型是非 DCOM Windows CE 平台支持的唯一线程模型。"
#endif

using namespace ATL;



enum class ErrorMode : DWORD
{
	ProbeForError = 0,
	StopOnError,
	ShowMessageOnError
};


// CTTSEngine

class ATL_NO_VTABLE CTTSEngine :
	public CComObjectRootEx<CComMultiThreadModel>,
	public CComCoClass<CTTSEngine, &CLSID_TTSEngine>,
	public ISpTTSEngine,
	public ISpObjectWithToken,
	public ISupportErrorInfo
{
public:
	CTTSEngine()
	{
	}

DECLARE_REGISTRY_RESOURCEID(106)

DECLARE_NOT_AGGREGATABLE(CTTSEngine)

BEGIN_COM_MAP(CTTSEngine)
	COM_INTERFACE_ENTRY(ISpTTSEngine)
	COM_INTERFACE_ENTRY(ISpObjectWithToken)
	COM_INTERFACE_ENTRY(ISupportErrorInfo)
END_COM_MAP()



	DECLARE_PROTECT_FINAL_CONSTRUCT()

	HRESULT FinalConstruct()
	{
		return S_OK;
	}

	void FinalRelease()
	{
		// Every Speak() joins its worker thread before it returns, so nothing
		// is running by the time the engine is released.
	}

public: // Interface implementation

	// ISpObjectWithToken 
	STDMETHODIMP SetObjectToken(ISpObjectToken* pToken) noexcept override;
	STDMETHODIMP GetObjectToken(ISpObjectToken** ppToken) noexcept override
	{
		return SpGenericGetObjectToken(ppToken, m_cpToken);
	}

	// ISpTTSEngine
	STDMETHODIMP Speak(DWORD dwSpeakFlags,
		REFGUID rguidFormatId, const WAVEFORMATEX* pWaveFormatEx,
		const SPVTEXTFRAG* pTextFragList, ISpTTSEngineSite* pOutputSite) noexcept override;
	STDMETHODIMP GetOutputFormat(const GUID* pTargetFormatId, const WAVEFORMATEX* pTargetWaveFormatEx,
		GUID* pDesiredFormatId, WAVEFORMATEX** ppCoMemDesiredWaveFormatEx) noexcept override;

	// ISupportErrorInfo
	STDMETHODIMP InterfaceSupportsErrorInfo(REFIID riid) noexcept override
	{
		if (InlineIsEqualGUID(riid, IID_ISpTTSEngine) || InlineIsEqualGUID(riid, IID_ISpObjectWithToken))
			return S_OK;
		return S_FALSE;
	}

private:
	struct TextOffsetMapping
	{
		ULONG ulSAPITextOffset;
		ULONG ulSSMLTextOffset;
		constexpr TextOffsetMapping(ULONG ulSAPITextOffset, ULONG ulSSMLTextOffset) noexcept
			: ulSAPITextOffset(ulSAPITextOffset), ulSSMLTextOffset(ulSSMLTextOffset) {}
	};

	struct BookmarkInfo
	{
		ULONG ulSAPITextOffset;
		std::wstring name;
		constexpr BookmarkInfo(ULONG ulSAPITextOffset, std::wstring name) noexcept
			: ulSAPITextOffset(ulSAPITextOffset), name(name) {}
	};

private:
	ISpTTSEngineSite* m_pOutputSite = nullptr;
	std::recursive_mutex m_outputSiteMutex;

private: // Member variables

	CComPtr<ISpObjectToken> m_cpToken;
	CComPtr<ISpPhoneConverter> m_phoneConverter;
	std::unique_ptr<RustTts::Engine> m_rustTts;
	bool m_rustTtsUseSsml = false;
	// rust-tts-wrapper engine id in use ("sherpaonnx", "azure", ...).
	std::string m_rustTtsEngineId;

	// ---- Synthesis pipeline (SynthesisPipeline.h) ----
	// The utterance is synthesised on a worker thread, a sentence at a time,
	// and what it produces is queued for SAPI's thread to write.
	SynthesisPipeline::Queue m_queue;             // between the worker and SAPI's thread
	SynthesisPipeline::PieceAssembler m_piece;    // what the sentence in hand has produced
	std::thread m_worker;
	std::atomic_bool m_stopRequested{ false };

	// Worker-thread state.
	size_t m_pieceStart = 0;                      // where the piece in hand begins in the plain text
	size_t m_flushAtBytes = 0;                    // audio of a piece held before it goes to the queue
	ULONGLONG m_utteranceAudioBytes = 0;          // audio the utterance has queued
	// This voice hands its estimated word events over only after a sentence's
	// audio is complete (so the first sentence is kept until it is complete
	// too, as later ones always are). Learned from the first sentence that
	// showed it; voices that hand events over in step keep their quick start.
	bool m_holdFromStart = false;

	// Of the audio SAPI asked the engine to render (the format passed to Speak).
	double m_bytesPerSecond = 24000.0 * 2;

	// Boundary events queued during synthesis, delivered via SAPI AddEvents
	struct PendingBoundary {
		ULONGLONG audioByteOffset;
		ULONG textOffset;
		ULONG textLen;
	};
	std::vector<PendingBoundary> m_pendingBoundaries;
	size_t m_boundaryIndex = 0;
	ULONGLONG m_totalAudioBytesWritten = 0;

	// Maps plain text character positions → SAPI source text positions.
	// Populated by ExtractSherpaPlainTextWithMap(). Used by boundary
	// callback to translate Rust's plain-text offsets back to SAPI offsets.
	std::vector<ULONG> m_plainToSapiMap;

	// The plain text sent to the engine for the current utterance (empty in
	// SSML/sentinel modes). Engines that report word boundaries without
	// source coordinates (qwen3-local, omnivoice-local) get their positions
	// recovered by locating each reported word in this text.
	std::wstring m_plainSpeakText;
	size_t m_boundarySearchPos = 0;

	ErrorMode m_errorMode = ErrorMode::ProbeForError;
	bool m_isEdgeVoice = false;
	bool m_onlineDelayOptimization = false;
	bool m_compensatedSilenceWritten = false;
	ULONG m_lastSilentBytes = 0;
	ULONG m_compensatedSilentBytes = 0;
	DWORD m_lastSpeakCompletedTicks = 0;
	DWORD m_thisSpeakStartedTicks = 0;

	std::wstring m_localeName;
	std::wstring m_onlineVoiceName;

	std::wstring m_ssml; // translated SSML

	std::vector<TextOffsetMapping> m_offsetMappings;
	size_t m_mappingIndex = 0;

	std::vector<BookmarkInfo> m_bookmarks;
	size_t m_bookmarkIndex = 0;

	// Mark names queued as SPEI_TTS_BOOKMARK (SPET_LPARAM_IS_STRING). SAPI
	// does not copy string params — these must outlive the client's event
	// pump, so they live until the next utterance clears them.
	std::deque<std::wstring> m_markEventNames;

private:
	int OnAudioData(uint8_t* data, uint32_t len);

private: // Private methods

	void InitPhoneConverter();
	void InitVoice();
	bool InitRustTtsVoice(ISpDataKey* pConfigKey);

	// The worker thread: synthesises the utterance a sentence at a time.
	// Catches whatever the synthesis throws, and always tells the queue it
	// has finished.
	void SynthesizeOnWorker(std::wstring text, bool useSsml, float volume);
	void SynthesizeOnWorkerImpl(const std::wstring& text, bool useSsml, float volume);
	// Hands what the piece in hand has produced to the queue.
	void EmitPiece(bool complete);
	// Whether SAPI has asked for the utterance to be dropped.
	bool SiteAborted() const noexcept;

	void FinishSimulatingBookmarkEvents(ULONGLONG streamOffset);

	void AppendTextFragToSsml(const SPVTEXTFRAG* pTextFrag);
	void AppendPhonemesToSsml(const SPPHONEID* pPhoneIds);
	void AppendSAPIContextToSsml(const SPVCONTEXT& context);
	bool BuildSSML(const SPVTEXTFRAG* pTextFragList);
	std::wstring StripSSML(const std::wstring& ssml);

	/// Extract plain text from SAPI fragments AND build a character position
	/// map (plain text pos → SAPI source pos) for boundary event translation.
	std::wstring ExtractSherpaPlainTextWithMap(const SPVTEXTFRAG* pTextFragList);

	/// Translate a plain-text character offset to SAPI source offset.
	ULONG TranslateOffset(ULONG plainOffset) const;

	void MapTextOffset(ULONG& ulSSMLOffset, ULONG& ulTextLen);

	template <class Exception, class... Args>
	HRESULT OnException(
		Exception&& exception,
		FormatStringT<Args..., Exception> logFormat,
		Args&&... logArgs) noexcept;

private: // Static members

	// 24kHz 16Bit mono. Of the silence held back for online voices in
	// OnAudioData, which no voice enables today.
	static constexpr DWORD nWaveBytesPerMSec = 24000 * 16 / 8 / 1000;
};

OBJECT_ENTRY_AUTO(__uuidof(TTSEngine), CTTSEngine)

template <class Exception, class... Args>
HRESULT CTTSEngine::OnException(
	Exception&& ex,
	FormatStringT<Args..., Exception> logFormat,
	Args&&... logArgs) noexcept
{
	using T = std::remove_cvref_t<Exception>;

	try
	{
		std::wstring wmsg = StringToWString(ex.what());
		Error(wmsg.c_str());
		LogErr(logFormat, std::forward<Args>(logArgs)..., ex);
		if (m_errorMode == ErrorMode::ShowMessageOnError)
		{
			if constexpr (std::is_base_of_v<std::system_error, T>)
			{
				auto& cat = ex.code().category();
				if (cat != std::system_category()
					&& cat != sapi_category())
					wmsg.insert(0, L"Network connection error:\r\n\r\n");
			}
			MessageBoxW(NULL, wmsg.c_str(), L"VoiceGardenSAPIAdapter", MB_ICONEXCLAMATION | MB_SYSTEMMODAL);
		}
	}
	catch (...) {}

	if constexpr (std::is_base_of_v<std::system_error, T>)
	{
		auto& cat = ex.code().category();
		if (cat == std::system_category() || cat == asio::system_category())
			return HRESULT_FROM_WIN32(ex.code().value());
		else if (cat == sapi_category())
			return static_cast<HRESULT>(ex.code().value());
		return E_FAIL;
	}
	else if constexpr (std::is_base_of_v<std::invalid_argument, T>)
		return E_INVALIDARG;
	else
		return E_FAIL;
}
