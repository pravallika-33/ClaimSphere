# The Document Reader as a container. Keys and tokens come from the environment at run time, never from the image.
FROM python:3.13-slim

ENV PYTHONDONTWRITEBYTECODE=1 \
    PYTHONUNBUFFERED=1 \
    PIP_NO_CACHE_DIR=1

WORKDIR /service
COPY requirements.txt .
RUN pip install -r requirements.txt

COPY app ./app

# Runs as an ordinary user, not root.
RUN useradd --create-home --uid 10001 reader
USER reader

EXPOSE 5050
HEALTHCHECK --interval=30s --timeout=3s --start-period=5s \
    CMD python -c "import urllib.request; urllib.request.urlopen('http://localhost:5050/health', timeout=2)"

CMD ["uvicorn", "app.main:app", "--host", "0.0.0.0", "--port", "5050"]
