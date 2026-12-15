from app.config import load_settings


def test_providers_come_from_environment_variables():
    settings = load_settings(
        {
            "READER_AI_GROQ_BASE_URL": "https://api.groq.com/openai/v1/",
            "READER_AI_GROQ_TOKEN": "t1",
            "READER_AI_OLLAMA_BASE_URL": "http://localhost:11434/v1",
            "READER_AI_EMPTY_BASE_URL": "  ",
        }
    )

    assert set(settings.providers) == {"GROQ", "OLLAMA"}
    assert settings.provider("Groq").base_url == "https://api.groq.com/openai/v1"
    assert settings.provider("groq").token == "t1"
    assert settings.provider("Ollama").token is None
    assert settings.provider("HuggingFace") is None
    assert settings.provider("../GROQ") is None


def test_a_shared_key_shorter_than_32_characters_counts_as_none():
    assert load_settings({"READER_SHARED_KEY": "x" * 31}).shared_key is None
    assert load_settings({"READER_SHARED_KEY": " " + "x" * 32 + " "}).shared_key == "x" * 32
    assert load_settings({}).shared_key is None
